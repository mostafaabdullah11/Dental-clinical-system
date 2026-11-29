using System.Net;
using System.Text.Json;
using Clinic.Api.Composition;
using Clinic.IntegrationTests.Crm;
using Clinic.IntegrationTests.Finance;
using Clinic.IntegrationTests.Infrastructure;
using Clinic.Persistence.Operations;
using Clinic.SharedKernel.Security;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Clinic.IntegrationTests.Clinical;

/// <summary>
/// The Doctor side end to end (Owner decision 2026-10-31): Reception → Doctor real-time handoff, the read-only intake, multiple
/// work items, every procedure path, internal Lab Cost, prosthetic installment months, next appointment / prescription / referral,
/// finalization and the Manager-defined, Doctor read-only working schedule.
/// </summary>
public sealed class DoctorModuleTests(ApiFixture fixture)
{
    private static readonly TimeZoneInfo Cairo = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");

    private DateOnly ClinicToday() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(fixture.Factory.Clock.UtcNow, Cairo).DateTime);

    private static IEnumerable<JsonElement> Queue(JsonElement today) => today.GetProperty("queue").EnumerateArray();

    // ---------- Reception → Doctor handoff ----------

    [Fact] // 1, 2: the arrival is in the right Doctor's queue at once and pushed on that Doctor's live stream; never in another Doctor's
    public async Task Arrival_reaches_the_right_doctor_queue_immediately_and_live()
    {
        using var w = await Task3.WorldAsync(fixture);
        var other = await fixture.CreateDoctorAsync(w.Manager);
        using var otherClient = await fixture.LoginAsync(other.UserName);
        var appointment = await Task3.BookAsync(w.SalesClient, w.Patient.Id, w.Doctor.StaffId, Task3.Now(fixture), reason: "ألم في الضرس");

        using var stream = await LiveDayAsync(w.DoctorClient);
        var first = await stream.NextAsync();
        Assert.DoesNotContain(Queue(first), q => q.GetProperty("appointmentId").GetGuid() == appointment.Id());

        await Http.ExpectAsync(await w.SalesClient.PostAsync($"/api/sales/appointments/{appointment.Id()}/arrival"), HttpStatusCode.Created);

        // Pushed on the open stream (no browser refresh), with the Doctor-safe item only.
        var pushed = await stream.NextAsync();
        var item = Queue(pushed).Single(q => q.GetProperty("appointmentId").GetGuid() == appointment.Id());
        Assert.Equal(w.PatientName, item.GetProperty("patient").GetProperty("fullName").GetString());
        Assert.Equal("ألم في الضرس", item.GetProperty("reason").GetString());
        Assert.NotEqual(JsonValueKind.Null, item.GetProperty("arrivedAt").ValueKind);
        Assert.DoesNotContain(w.PatientPhone, pushed.GetRawText());

        // The plain reads agree, and the other Doctor never sees it.
        Assert.Contains(Queue(await Http.JsonAsync(await w.DoctorClient.GetAsync("/api/doctor/today"))),
            q => q.GetProperty("appointmentId").GetGuid() == appointment.Id());
        Assert.Contains((await Http.JsonAsync(await w.DoctorClient.GetAsync("/api/doctor/queue"))).EnumerateArray(),
            q => q.GetProperty("appointmentId").GetGuid() == appointment.Id());
        Assert.DoesNotContain(Queue(await Http.JsonAsync(await otherClient.GetAsync("/api/doctor/today"))),
            q => q.GetProperty("appointmentId").GetGuid() == appointment.Id());
        Assert.DoesNotContain(appointment.Id().ToString(), await (await otherClient.GetAsync("/api/doctor/queue")).Content.ReadAsStringAsync());
    }

    [Fact] // 3: another arrival never touches the Doctor's active Visit; it only joins the queue
    public async Task Arrival_during_an_active_visit_only_joins_the_queue()
    {
        using var w = await Task3.WorldAsync(fixture);
        var (visitId, appointmentId, _) = await Task3.PricedVisitAsync(fixture, w);
        var before = await Task3.GetVisitAsync(w.DoctorClient, visitId);

        var second = await PatientFixtures.RegisterAsync(w.SalesClient, "010" + Random.Shared.Next(10_000_000, 99_999_999), "مريض ثان " + Guid.NewGuid().ToString("N")[..4]);
        var next = await Task3.BookAsync(w.SalesClient, second.Id, w.Doctor.StaffId, Task3.Now(fixture));
        await Http.ExpectAsync(await w.SalesClient.PostAsync($"/api/sales/appointments/{next.Id()}/arrival"), HttpStatusCode.Created);

        var after = await Task3.GetVisitAsync(w.DoctorClient, visitId);
        Assert.Equal("InProgress", after.GetProperty("status").GetString());
        Assert.True(after.GetProperty("canEdit").GetBoolean());
        Assert.Equal(before.GetProperty("treatments").GetRawText(), after.GetProperty("treatments").GetRawText());
        var today = await Http.JsonAsync(await w.DoctorClient.GetAsync("/api/doctor/today"));
        Assert.Contains(Queue(today), q => q.GetProperty("appointmentId").GetGuid() == next.Id());
        Assert.DoesNotContain(Queue(today), q => q.GetProperty("appointmentId").GetGuid() == appointmentId);
        Assert.Equal("InTreatment", today.GetProperty("appointments").EnumerateArray().Single(a => a.Id() == appointmentId).GetProperty("status").GetString());
    }

    [Fact] // the live stream is the Doctor's own (Sales / Manager 403) and never renews the idle session
    public async Task Live_stream_is_doctor_only_and_is_background_traffic()
    {
        using var w = await Task3.WorldAsync(fixture);
        await Http.ProblemAsync(await w.SalesClient.GetAsync("/api/doctor/today/stream"), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await w.Manager.GetAsync("/api/doctor/today/stream"), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await w.SalesClient.GetAsync("/api/doctor/today"), HttpStatusCode.Forbidden);
        using var anonymous = fixture.Factory.CreateApiClient();
        await Http.ProblemAsync(await anonymous.GetAsync("/api/doctor/today/stream"), HttpStatusCode.Unauthorized);

        var endpoint = fixture.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Single(e => e.RoutePattern.RawText == "/api/doctor/today/stream");
        Assert.NotNull(endpoint.Metadata.GetMetadata<DoesNotExtendSessionMetadata>());
        Assert.Contains(EndpointAuthorizationValidator.Describe(fixture.Factory.Services.GetRequiredService<EndpointDataSource>()),
            r => r.Route == "/api/doctor/today/stream" && r.PermissionKeys.Contains(PermissionKeys.SchedulingQueueReadOwn));
    }

    // ---------- Patient workspace: intake and privacy ----------

    [Fact] // 4, 5, 6: the Doctor reads the Reception intake read-only; never contact / CRM / Original Sales
    public async Task Doctor_reads_reception_intake_read_only_without_contact_data()
    {
        using var w = await Task3.WorldAsync(fixture);
        await Http.JsonAsync(await w.SalesClient.PutAsync($"/api/sales/patients/{w.Patient.Id}/medical-history",
            new { hasAllergy = true, hasDiabetes = false, hasHeartProblems = true, isTakingMedications = true, lastDentalVisit = "منذ عامين" }));

        var intake = await Http.JsonAsync(await w.DoctorClient.GetAsync($"/api/doctor/patients/{w.Patient.Id}/medical-history"));
        Assert.True(intake.GetProperty("hasAllergy").GetBoolean());
        Assert.False(intake.GetProperty("hasDiabetes").GetBoolean());
        Assert.True(intake.GetProperty("hasHeartProblems").GetBoolean());
        Assert.Equal(JsonValueKind.Null, intake.GetProperty("isSmoker").ValueKind);
        Assert.Equal("منذ عامين", intake.GetProperty("lastDentalVisit").GetString());

        await Http.ProblemAsync(await w.DoctorClient.PutAsync($"/api/sales/patients/{w.Patient.Id}/medical-history", new { hasAllergy = false }),
            HttpStatusCode.Forbidden);
        var doctorWrite = await w.DoctorClient.PutAsync($"/api/doctor/patients/{w.Patient.Id}/medical-history", new { hasAllergy = false });
        Assert.False(doctorWrite.IsSuccessStatusCode);
        Assert.True((await Http.JsonAsync(await w.DoctorClient.GetAsync($"/api/doctor/patients/{w.Patient.Id}/medical-history"))).GetProperty("hasAllergy").GetBoolean());

        var appointment = await Task3.BookAsync(w.SalesClient, w.Patient.Id, w.Doctor.StaffId, Task3.Now(fixture), salesNotes: "ملاحظة استقبال سرية");
        await Http.ExpectAsync(await w.SalesClient.PostAsync($"/api/sales/appointments/{appointment.Id()}/arrival"), HttpStatusCode.Created);
        foreach (var url in new[] { $"/api/doctor/patients/{w.Patient.Id}", "/api/doctor/today", "/api/doctor/queue", $"/api/doctor/patients/{w.Patient.Id}/medical-history" })
        {
            var raw = await (await w.DoctorClient.GetAsync(url)).Content.ReadAsStringAsync();
            Assert.DoesNotContain(w.PatientPhone, raw);
            Assert.DoesNotContain("ملاحظة استقبال سرية", raw);
            foreach (var member in new[] { "phone", "whatsapp", "email", "address", "crmNotes", "salesNotes", "originalSales", "patientSource" })
            {
                Assert.DoesNotContain($"\"{member}", raw, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    // ---------- Treatment flow ----------

    [Fact] // 10, 18, 19, 20, 21, 22, 23, 24: two work items in one Visit, prescription, referral, optional next appointment, finalize
    public async Task One_visit_with_multiple_work_items_prescription_referral_and_next_appointment_finalizes()
    {
        using var w = await Task3.WorldAsync(fixture);
        var appointment = await Task3.BookAsync(w.SalesClient, w.Patient.Id, w.Doctor.StaffId, Task3.Now(fixture));
        await Http.ExpectAsync(await w.SalesClient.PostAsync($"/api/sales/appointments/{appointment.Id()}/arrival"), HttpStatusCode.Created);
        var visit = await Task3.StartVisitAsync(w.DoctorClient, w.Patient.Id, appointment.Id());

        var rootCanal = (await Task3.AddTreatmentAsync(w.DoctorClient, visit.Id(), "RootCanal", ["46"])).LastTreatment();
        await Task3.PriceAsync(w.DoctorClient, rootCanal.GetProperty("recordId").GetGuid(), "1500.00");
        var filling = (await Task3.AddTreatmentAsync(w.DoctorClient, visit.Id(), "Filling", ["47"], new { filling_type = "Composite", composite_zone = "Posterior" }))
            .LastTreatment();
        await Task3.PriceAsync(w.DoctorClient, filling.GetProperty("recordId").GetGuid(), "600.00");
        var line = (await Task3.GetVisitAsync(w.DoctorClient, visit.Id())).GetProperty("treatments").EnumerateArray()
            .Single(t => t.GetProperty("recordId").GetGuid() == filling.GetProperty("recordId").GetGuid()).GetProperty("ownPricing");
        await Http.JsonAsync(await w.DoctorClient.PutAsync($"/api/doctor/pricing-lines/{line.GetProperty("lineId").GetString()}/discount",
            new { discount = "100.00", expectedEntrySeq = 0 }));

        var current = await Task3.GetVisitAsync(w.DoctorClient, visit.Id());
        Assert.Equal(2, current.GetProperty("treatments").GetArrayLength());
        Assert.Equal(2, current.GetProperty("treatments").EnumerateArray().Select(t => t.GetProperty("case").Id()).Distinct().Count()); // Visit ≠ Case

        // Prescription and referral through the existing systems, from inside the Visit flow.
        await Http.ExpectAsync(await w.DoctorClient.PostAsync($"/api/doctor/visits/{visit.Id()}/prescriptions", new
        {
            generalNotes = "بعد الأكل",
            items = new[] { new { id = (Guid?)null, medicationName = "Amoxicillin 500mg", dosage = "1", frequency = "3 مرات", duration = "5 أيام", instructions = (string?)null } },
        }), HttpStatusCode.Created);
        await Http.ExpectAsync(await w.DoctorClient.PostAsync($"/api/doctor/visits/{visit.Id()}/referrals", new
        {
            referralType = "Surgery", reason = "ضرس عقل منطمر", notes = "ملاحظة طبية", followUpInstructions = "حجز موعد جراحة",
        }), HttpStatusCode.Created);

        // The next appointment is optional and Doctor-chosen: no date → refused (nothing is ever booked on an assumed interval).
        var noDate = await Http.ProblemAsync(await w.DoctorClient.PostAsync("/api/doctor/appointments/follow-up",
            new { visitId = visit.Id(), startAt = (DateTimeOffset?)null, durationMinutes = 30, reason = "استكمال علاج العصب" }), HttpStatusCode.BadRequest);
        Assert.NotEmpty(noDate.FieldCodes("startAt"));
        var chosen = (await Task3.ClinicTomorrowNoonAsync(fixture)).AddDays(9).AddMinutes(30);
        var followUp = await Http.JsonAsync(await w.DoctorClient.PostAsync("/api/doctor/appointments/follow-up",
            new { visitId = visit.Id(), startAt = chosen, durationMinutes = 45, reason = "استكمال علاج العصب", kind = "Standard" }), HttpStatusCode.Created);
        var booked = (await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/appointments?patientId={w.Patient.Id}")))
            .EnumerateArray().Single(a => a.Id() == followUp.Id());
        Assert.Equal(chosen, booked.GetProperty("startAt").GetDateTimeOffset());
        Assert.Equal(45, booked.GetProperty("durationMinutes").GetInt32());
        Assert.Equal("Scheduled", booked.GetProperty("status").GetString());
        Assert.Equal(1, await fixture.Database.ScalarAsync<long>(
            $"SELECT count(*) FROM scheduling.appointments WHERE patient_id = '{w.Patient.Id}' AND start_at > now() + interval '1 day'"));

        await Task3.FinalizeAsync(w.DoctorClient, visit.Id());
        var balance = await Task4.BalanceAsync(w.SalesClient, w.Patient.Id);
        var charges = balance.GetProperty("charges").EnumerateArray().Where(c => c.GetProperty("visitId").GetGuid() == visit.Id()).ToList();
        Assert.Equal([500m, 1500m], charges.Select(c => c.Money("billed")).Order());
        Assert.Equal(2000m, charges.Sum(c => c.Money("outstanding")));
        var completed = await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/appointments/{appointment.Id()}"));
        Assert.Equal("Completed", completed.GetProperty("status").GetString());
        Assert.NotEqual(JsonValueKind.Null, completed.GetProperty("visitEndedAt").ValueKind);

        await using var connection = new NpgsqlConnection(fixture.Database.ConnectionFor("clinic_app"));
        Assert.All(await OperationalChecks.RunIntegrityAsync(connection, CancellationToken.None), r => Assert.True(r.Violations == 0, $"{r.Check} = {r.Violations}"));
    }

    [Fact] // 11 (backend half): every catalog procedure path is accepted with its own fields; wrong combinations are refused
    public async Task Every_procedure_path_is_accepted_with_its_own_fields()
    {
        using var w = await Task3.WorldAsync(fixture);
        var catalog = (await Http.JsonAsync(await w.DoctorClient.GetAsync("/api/doctor/procedure-types"))).EnumerateArray()
            .Select(t => t.GetProperty("code").GetString()!).ToHashSet();
        Assert.Equal(new[]
        {
            "DeepCleaning", "Extraction", "Filling", "FixedProsthetics", "Implant", "LaserBleaching", "Orthodontics", "Other", "PediatricExtraction",
            "PediatricOther", "PediatricPulpectomy", "PediatricPulpotomy", "PediatricSpaceMaintainer", "PediatricStainlessSteelCrown", "PediatricZirconCrown",
            "Polishing", "RemovableProsthetics", "RootCanal", "ScalingCleaning",
        }.Order(), catalog.Order());

        var visit = await Task3.StartVisitAsync(w.DoctorClient, w.Patient.Id);
        (string Code, string[]? Teeth, object? Details)[] paths =
        [
            ("RootCanal", ["11"], null),
            ("Filling", ["12"], new { filling_type = "GIC" }),
            ("Filling", ["13"], new { filling_type = "Composite", composite_zone = "Anterior" }),
            ("Filling", ["14"], new { filling_type = "Composite", composite_zone = "Posterior" }),
            ("Extraction", ["18"], new { extraction_type = "Simple" }),
            ("Extraction", ["28"], new { extraction_type = "Surgical" }),
            ("Extraction", ["38"], new { extraction_type = "AdvancedSurgical" }),
            ("PediatricPulpotomy", ["54"], null), ("PediatricPulpectomy", ["64"], null), ("PediatricSpaceMaintainer", ["75"], null),
            ("PediatricStainlessSteelCrown", ["84"], null), ("PediatricExtraction", ["85"], null), ("PediatricZirconCrown", ["51"], null),
            ("PediatricOther", null, new { name = "تطبيق فلورايد" }),
            ("Implant", ["36"], null),
            ("FixedProsthetics", ["21"], new { material = "PorcelainPFM" }),
            ("FixedProsthetics", ["22"], new { material = "Zirconia" }),
            ("FixedProsthetics", ["23"], new { material = "Emax" }),
            ("RemovableProsthetics", ["41", "42", "43"], new { type = "Complete", material = "FlexibleAcrylic" }),
            ("RemovableProsthetics", ["45", "46"], new { type = "Partial", material = "StandardAcrylic" }),
            ("ScalingCleaning", null, null), ("DeepCleaning", null, null), ("Polishing", null, null),
            ("LaserBleaching", null, new { quality = "Basic" }),
            ("LaserBleaching", null, new { quality = "HighQuality" }),
            ("Other", ["31"], new { name = "تركيب جبيرة", details = "جبيرة ليلية" }),
        ];
        foreach (var (code, teeth, details) in paths)
        {
            await Http.ExpectAsync(await w.DoctorClient.PostAsync($"/api/doctor/visits/{visit.Id()}/treatments", new { procedureCode = code, teeth, area = (string?)null, details }),
                HttpStatusCode.Created);
        }

        // Area instead of a tooth where the procedure is still recorded on optional teeth (Owner decision 2026-11-13: prosthetics and
        // cleaning no longer take an area — see TreatmentScopeRulesTests).
        await Http.ExpectAsync(await w.DoctorClient.PostAsync($"/api/doctor/visits/{visit.Id()}/treatments",
            new { procedureCode = "Other", teeth = (string[]?)null, area = "الفك العلوي", details = new { name = "واقي ليلي" } }), HttpStatusCode.Created);
        Assert.Equal(paths.Length + 1, (await Task3.GetVisitAsync(w.DoctorClient, visit.Id())).GetProperty("treatments").GetArrayLength());

        // Orthodontics is a case of its own through the existing ortho route (never the generic one).
        await Http.ProblemAsync(await w.DoctorClient.PostAsync($"/api/doctor/visits/{visit.Id()}/treatments", new { procedureCode = "Orthodontics", details = new { areas = "UpperArch" } }),
            HttpStatusCode.UnprocessableEntity);
        await Http.ExpectAsync(await w.DoctorClient.PostAsync($"/api/doctor/visits/{visit.Id()}/orthodontic-cases",
            new { area = "UpperArch", applianceType = (string?)null, grossTotalPrice = "24000.00", depositAmount = "4000.00", numberOfMonths = 10 }), HttpStatusCode.Created);

        // Procedure-specific fields are enforced, not just hidden in the UI.
        foreach (var (code, teeth, details) in new (string, string[]?, object?)[]
                 {
                     ("Filling", ["15"], new { filling_type = "Composite" }), ("Filling", ["16"], new { filling_type = "GIC", composite_zone = "Anterior" }),
                     ("Extraction", ["17"], null), ("RootCanal", ["26", "27"], null), ("FixedProsthetics", ["24"], null),
                     ("RemovableProsthetics", ["44"], new { type = "Complete" }), ("LaserBleaching", null, null), ("Other", null, null),
                     ("RootCanal", ["99"], null),
                 })
        {
            await Http.ProblemAsync(await w.DoctorClient.PostAsync($"/api/doctor/visits/{visit.Id()}/treatments", new { procedureCode = code, teeth, details }),
                HttpStatusCode.UnprocessableEntity);
        }
    }

    // ---------- Lab Cost and prosthetic installment months ----------

    [Fact] // 12, 13, 14, 15, 16: Fixed Lab required; Lab Cost Manager-only; installment months persisted, locked at the charge, plan for Sales
    public async Task Prosthetic_case_lab_cost_and_installment_months_flow_to_each_audience()
    {
        using var w = await Task3.WorldAsync(fixture);
        await Task4.SetLabPercentageAsync(w.Manager, "20.00");
        var visit = await Task3.StartVisitAsync(w.DoctorClient, w.Patient.Id);
        var crown = (await Task3.AddTreatmentAsync(w.DoctorClient, visit.Id(), "FixedProsthetics", ["11", "21"], new { material = "Zirconia" })).LastTreatment();
        var caseId = crown.GetProperty("case").Id();
        var recordId = crown.GetProperty("recordId").GetGuid();

        // Months belong to the performing Doctor's priced work: unknown before the price exists.
        await Http.ProblemAsync(await w.DoctorClient.PutAsync($"/api/doctor/installment-plans/{caseId}", new { months = 6 }), HttpStatusCode.NotFound);
        await Task3.PriceAsync(w.DoctorClient, recordId, "10000.00");
        var line = (await Task3.GetVisitAsync(w.DoctorClient, visit.Id())).LastTreatment().GetProperty("ownPricing");
        await Http.JsonAsync(await w.DoctorClient.PutAsync($"/api/doctor/pricing-lines/{line.GetProperty("lineId").GetString()}/discount",
            new { discount = "1000.00", expectedEntrySeq = 0 }));

        Assert.Equal(6, (await Http.JsonAsync(await w.DoctorClient.PutAsync($"/api/doctor/installment-plans/{caseId}", new { months = 6 }))).GetProperty("months").GetInt32());
        var set = await Http.JsonAsync(await w.DoctorClient.PutAsync($"/api/doctor/installment-plans/{caseId}", new { months = 9 }));
        Assert.Equal(9, set.GetProperty("months").GetInt32());
        Assert.False(set.GetProperty("locked").GetBoolean());
        await Http.ProblemAsync(await w.DoctorClient.PutAsync($"/api/doctor/installment-plans/{caseId}", new { months = 0 }), HttpStatusCode.BadRequest);
        await Http.ProblemAsync(await w.Manager.PutAsync($"/api/doctor/installment-plans/{caseId}", new { months = 3 }), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await w.SalesClient.GetAsync($"/api/doctor/installment-plans/{caseId}"), HttpStatusCode.Forbidden);

        // Implant (Fixed lab model) is not a prosthetic installment case.
        var implant = (await Task3.AddTreatmentAsync(w.DoctorClient, visit.Id(), "Implant", ["36"])).LastTreatment();
        await Task3.PriceAsync(w.DoctorClient, implant.GetProperty("recordId").GetGuid(), "12000.00");
        Assert.Equal("installment_plan.not_eligible", (await Http.ProblemAsync(
            await w.DoctorClient.PutAsync($"/api/doctor/installment-plans/{implant.GetProperty("case").Id()}", new { months = 6 }), HttpStatusCode.UnprocessableEntity)).Code());

        // The Fixed Lab amount is required before finalization (never silently zero).
        var refused = await Http.ProblemAsync(await w.DoctorClient.PostAsync($"/api/doctor/visits/{visit.Id()}/finalize", null,
            (await Task3.GetVisitAsync(w.DoctorClient, visit.Id())).Version()), HttpStatusCode.UnprocessableEntity);
        Assert.Equal("fixed_lab.initial_required", refused.Code());
        await Http.ExpectAsync(await w.DoctorClient.PostAsync($"/api/doctor/fixed-lab/{caseId}", new { amount = "2500.00" }), HttpStatusCode.Created);
        await Http.ExpectAsync(await w.DoctorClient.PostAsync($"/api/doctor/fixed-lab/{implant.GetProperty("case").Id()}",
            new { crownAmount = "2400.00", abutmentAmount = "200.00", screwAmount = "500.00" }), HttpStatusCode.Created); // 3,100 in all
        await Task3.FinalizeAsync(w.DoctorClient, visit.Id());

        // Locked once the charge exists; the history is insert-only.
        Assert.Equal("installment_plan.locked", (await Http.ProblemAsync(
            await w.DoctorClient.PutAsync($"/api/doctor/installment-plans/{caseId}", new { months = 12 }), HttpStatusCode.Conflict)).Code());
        Assert.True((await Http.JsonAsync(await w.DoctorClient.GetAsync($"/api/doctor/installment-plans/{caseId}"))).GetProperty("locked").GetBoolean());
        Assert.Equal(["1|6", "2|9"], await fixture.Database.ColumnAsync(
            $"SELECT revision_number || '|' || months FROM finance.installment_plan_revisions WHERE treatment_case_id = '{caseId}' ORDER BY 1"));
        Assert.Equal("42501", await fixture.Database.TryExecuteAsync("UPDATE finance.installment_plan_revisions SET months = 1", "clinic_app"));

        // Sales sees the patient-facing plan (9,000 over 9 months), never the Lab Cost.
        var chargeId = (await Task4.BalanceAsync(w.SalesClient, w.Patient.Id)).GetProperty("charges").EnumerateArray()
            .Single(c => c.GetProperty("treatmentCaseId").GetGuid() == caseId).Id();
        await Task4.PayAsync(w.SalesClient, w.Patient.Id, "1500.00", (chargeId, "1500.00"));
        var balance = await Task4.BalanceAsync(w.SalesClient, w.Patient.Id);
        var plan = balance.GetProperty("installmentPlans").EnumerateArray().Single();
        Assert.Equal(caseId, plan.GetProperty("treatmentCaseId").GetGuid());
        Assert.Equal(9, plan.GetProperty("months").GetInt32());
        Assert.Equal(9000m, plan.Money("total"));
        Assert.Equal(1000m, plan.Money("monthlyAmount"));
        var installments = plan.GetProperty("installments").EnumerateArray().ToList();
        Assert.Equal(9, installments.Count);
        Assert.Equal(ClinicToday().AddMonths(1), DateOnly.Parse(installments[0].GetProperty("dueDate").GetString()!, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(["Paid", "PartiallyPaid", "Upcoming"], installments.Take(3).Select(i => i.GetProperty("status").GetString()!).ToArray());
        Assert.Equal(500m, installments[1].Money("paid"));
        var raw = balance.GetRawText();
        Assert.DoesNotContain("2500", raw);
        Assert.DoesNotContain("3100", raw);
        Assert.DoesNotContain("\"lab", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("fixedLab", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("percentage", raw, StringComparison.OrdinalIgnoreCase);
        await Http.ProblemAsync(await w.SalesClient.GetAsync($"/api/manager/fixed-lab/{caseId}"), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await w.SalesClient.GetAsync($"/api/doctor/fixed-lab/{caseId}"), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await w.SalesClient.GetAsync("/api/manager/installment-plans"), HttpStatusCode.Forbidden);

        // The Manager has the Lab Cost (accounting) and the plans overview.
        Assert.Equal(2500m, (await Http.JsonAsync(await w.Manager.GetAsync($"/api/manager/fixed-lab/{caseId}"))).Money("currentAmount"));
        Assert.Equal(1500m, (await Http.JsonAsync(await w.Manager.GetAsync($"/api/manager/finance/charges?patientId={w.Patient.Id}")))
            .EnumerateArray().Single(c => c.Id() == chargeId).Money("lab")); // Lab-first priority
        var overview = (await Http.JsonAsync(await w.Manager.GetAsync("/api/manager/installment-plans"))).EnumerateArray()
            .Single(p => p.GetProperty("plan").GetProperty("treatmentCaseId").GetGuid() == caseId);
        Assert.Equal(w.Patient.Id, overview.GetProperty("patient").GetProperty("id").GetGuid());
        Assert.Equal(500m, overview.Money("nextDueAmount"));

        await using var connection = new NpgsqlConnection(fixture.Database.ConnectionFor("clinic_app"));
        Assert.All(await OperationalChecks.RunIntegrityAsync(connection, CancellationToken.None), r => Assert.True(r.Violations == 0, $"{r.Check} = {r.Violations}"));
    }

    // ---------- Manager-defined, Doctor read-only working schedule ----------

    [Fact] // 25, 26, 27, 28: the Manager defines and changes the standing week; the Doctor only reads it; booking guidance follows it
    public async Task Manager_defines_the_doctor_schedule_and_the_doctor_only_reads_it()
    {
        using var manager = await fixture.ManagerAsync();
        var doctor = await fixture.CreateDoctorAsync(manager);
        var sales = await fixture.CreateSalesAsync(manager);
        using var doctorClient = await fixture.LoginAsync(doctor.UserName);
        using var salesClient = await fixture.LoginAsync(sales.UserName);
        var url = $"/api/manager/doctors/{doctor.StaffId}/working-hours";

        Assert.False((await Http.JsonAsync(await manager.GetAsync(url))).GetProperty("defined").GetBoolean());
        var created = await manager.PutAsync(url, new
        {
            ranges = new[] { new { weekday = 0, start = "09:00", end = "13:00" }, new { weekday = 0, start = "17:00", end = "21:00" }, new { weekday = 2, start = "10:00", end = "18:00" } },
        });
        var schedule = await Http.JsonAsync(created);
        Assert.Equal(3, schedule.GetProperty("ranges").GetArrayLength());

        // The Doctor (and Sales) can never write it.
        foreach (var client in new[] { doctorClient, salesClient })
        {
            await Http.ProblemAsync(await client.PutAsync(url, new { ranges = Array.Empty<object>() }, created.Headers.ETag!.Tag), HttpStatusCode.Forbidden);
            await Http.ProblemAsync(await client.PutAsync($"/api/manager/doctors/{doctor.StaffId}/availability/2026-01-05", new { ranges = Array.Empty<object>() }),
                HttpStatusCode.Forbidden);
        }

        // The Doctor's جدولي shows it for the coming week.
        var weekStart = ClinicToday().AddDays(7);
        var sunday = Enumerable.Range(0, 7).Select(weekStart.AddDays).Single(d => d.DayOfWeek == DayOfWeek.Sunday);
        var tuesday = Enumerable.Range(0, 7).Select(weekStart.AddDays).Single(d => d.DayOfWeek == DayOfWeek.Tuesday);
        var week = await Http.JsonAsync(await doctorClient.GetAsync($"/api/doctor/schedule?weekStart={weekStart:yyyy-MM-dd}"));
        Assert.Equal(3, week.GetProperty("workingHours").GetArrayLength());
        // In date order (the coming week may start on any weekday, so Tuesday can come before Sunday).
        Assert.Equal(new[] { $"{sunday:yyyy-MM-dd} 09:00:00", $"{sunday:yyyy-MM-dd} 17:00:00", $"{tuesday:yyyy-MM-dd} 10:00:00" }.Order(StringComparer.Ordinal),
            week.GetProperty("ranges").EnumerateArray().Select(r => $"{r.GetProperty("date").GetString()} {r.GetProperty("start").GetString()}").ToArray());

        // Later changes: Manager only, with the version (no blind overwrite); overlapping ranges are refused.
        await Http.ProblemAsync(await manager.PutAsync(url, new { ranges = new[] { new { weekday = 1, start = "09:00", end = "12:00" } } }), (HttpStatusCode)428);
        await Http.ProblemAsync(await manager.PutAsync(url, new
        {
            ranges = new[] { new { weekday = 3, start = "09:00", end = "12:00" }, new { weekday = 3, start = "11:00", end = "14:00" } },
        }, created.Headers.ETag!.Tag), HttpStatusCode.Conflict);
        var changed = await Http.JsonAsync(await manager.PutAsync(url, new
        {
            ranges = new[] { new { weekday = 0, start = "10:00", end = "14:00" }, new { weekday = 4, start = "12:00", end = "20:00" } },
        }, created.Headers.ETag!.Tag));
        Assert.Equal(2, changed.GetProperty("ranges").GetArrayLength());
        Assert.Equal(2, await fixture.Database.ScalarAsync<long>(
            $"SELECT count(*) FROM scheduling.doctor_working_hours WHERE doctor_id = '{doctor.StaffId}' AND withdrawn_at IS NULL"));
        Assert.Equal(3, await fixture.Database.ScalarAsync<long>(
            $"SELECT count(*) FROM scheduling.doctor_working_hours WHERE doctor_id = '{doctor.StaffId}' AND withdrawn_at IS NOT NULL")); // history kept
        Assert.True(await fixture.Database.ScalarAsync<long>(
            $"SELECT count(*) FROM audit.audit_log WHERE action = 'scheduling.working_hours.saved' AND entity_id = '{doctor.StaffId}'") >= 2);

        var thursday = Enumerable.Range(0, 7).Select(weekStart.AddDays).Single(d => d.DayOfWeek == DayOfWeek.Thursday);
        var after = await Http.JsonAsync(await doctorClient.GetAsync($"/api/doctor/schedule?weekStart={weekStart:yyyy-MM-dd}"));
        Assert.Equal(new[] { $"{sunday:yyyy-MM-dd} 10:00:00", $"{thursday:yyyy-MM-dd} 12:00:00" }.Order(StringComparer.Ordinal),
            after.GetProperty("ranges").EnumerateArray().Select(r => $"{r.GetProperty("date").GetString()} {r.GetProperty("start").GetString()}").ToArray());

        // Sales booking guidance uses the same effective hours; a published week still overrides its own seven days.
        var slots = await Http.JsonAsync(await salesClient.GetAsync(
            $"/api/sales/availability/slots?doctorId={doctor.StaffId}&from={weekStart:yyyy-MM-dd}&to={weekStart.AddDays(13):yyyy-MM-dd}"));
        Assert.Equal(4, slots.GetProperty("ranges").GetArrayLength());
        var exceptionWeek = weekStart.AddDays(7);
        var draft = await manager.PutAsync($"/api/manager/doctors/{doctor.StaffId}/availability/{exceptionWeek:yyyy-MM-dd}", new
        {
            ranges = new[] { new { date = exceptionWeek.AddDays(1).ToString("yyyy-MM-dd"), start = "08:00", end = "09:00" } },
        });
        await Http.ExpectAsync(draft, HttpStatusCode.OK);
        var stillStanding = await Http.JsonAsync(await doctorClient.GetAsync($"/api/doctor/schedule?weekStart={exceptionWeek:yyyy-MM-dd}"));
        Assert.Equal(2, stillStanding.GetProperty("ranges").GetArrayLength()); // a draft changes nothing
        await Http.ExpectAsync(await manager.PostAsync($"/api/manager/doctors/{doctor.StaffId}/availability/{exceptionWeek:yyyy-MM-dd}/publish", null,
            draft.Headers.ETag!.Tag), HttpStatusCode.OK);
        var overridden = await Http.JsonAsync(await doctorClient.GetAsync($"/api/doctor/schedule?weekStart={exceptionWeek:yyyy-MM-dd}"));
        Assert.Equal([$"{exceptionWeek.AddDays(1):yyyy-MM-dd} 08:00:00"],
            overridden.GetProperty("ranges").EnumerateArray().Select(r => $"{r.GetProperty("date").GetString()} {r.GetProperty("start").GetString()}").ToArray());
    }

    // ---------- helpers ----------

    private static async Task<LiveDay> LiveDayAsync(ApiClient doctor)
    {
        var response = await doctor.Http.SendAsync(new HttpRequestMessage(HttpMethod.Get, "/api/doctor/today/stream"), HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
        return new LiveDay(response, new StreamReader(await response.Content.ReadAsStreamAsync()));
    }

    /// <summary>A minimal Server-Sent Events reader: returns the next <c>today</c> event's JSON.</summary>
    private sealed class LiveDay(HttpResponseMessage response, StreamReader reader) : IDisposable
    {
        public async Task<JsonElement> NextAsync()
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            string? eventName = null;
            while (await reader.ReadLineAsync(timeout.Token) is { } line)
            {
                if (line.StartsWith("event: ", StringComparison.Ordinal))
                {
                    eventName = line[7..];
                }
                else if (line.StartsWith("data: ", StringComparison.Ordinal) && eventName == "today")
                {
                    return JsonDocument.Parse(line[6..]).RootElement.Clone();
                }
            }

            throw new InvalidOperationException("The live stream ended without a today event.");
        }

        public void Dispose()
        {
            reader.Dispose();
            response.Dispose();
        }
    }
}
