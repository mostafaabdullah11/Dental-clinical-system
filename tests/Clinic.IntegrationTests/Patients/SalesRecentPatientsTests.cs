using System.Net;
using Clinic.IntegrationTests.Clinical;
using Clinic.IntegrationTests.Crm;
using Clinic.IntegrationTests.Finance;
using Clinic.IntegrationTests.Infrastructure;
using Xunit;

namespace Clinic.IntegrationTests.Patients;

/// <summary>
/// Sales / Reception «آخر المرضى» (Owner decision 2026-11-01): the most recently registered patients first, 10 per page, operational data
/// only (phone, age, last visit, next appointment, outstanding) — never clinical notes, measurements, prescriptions or Lab Cost.
/// </summary>
public sealed class SalesRecentPatientsTests(ApiFixture fixture)
{
    private static readonly string[] ClinicalMembers =
        ["\"teeth\"", "\"details\"", "\"steps\"", "\"measurements\"", "\"canalNumber\"", "\"lengthMm\"", "\"clinicalNotes\"", "\"medication",
         "\"prescription", "\"lab\"", "\"labCost\"", "\"fixedLab\"", "\"crmNotes\"", "\"originalSales", "\"procedure", "\"treatment"];

    [Fact]
    public async Task Recent_patients_are_newest_first_paged_by_ten_and_carry_operational_data_only()
    {
        using var w = await Task3.WorldAsync(fixture);
        try
        {
            // A patient with real clinical work: a root canal with canal lengths, notes, a prescription; finalized (Completed, charged).
            var (visitId, _, _) = await Task3.PricedVisitAsync(fixture, w);
            var visit = await Task3.GetVisitAsync(w.DoctorClient, visitId);
            var caseId = visit.LastTreatment().GetProperty("case").Id();
            await Http.JsonAsync(await w.DoctorClient.PutAsync($"/api/doctor/visits/{visitId}/cases/{caseId}/canal-measurements",
                new { canals = new[] { new { canalNumber = 1, lengthMm = "21.75" } } }));
            await Http.JsonAsync(await w.DoctorClient.PutAsync($"/api/doctor/visits/{visitId}",
                new { clinicalNotes = "ملاحظة-سريرية-قائمة-المبيعات", consultationFee = (string?)null }, (await Task3.GetVisitAsync(w.DoctorClient, visitId)).Version()));
            await Http.ExpectAsync(await w.DoctorClient.PostAsync($"/api/doctor/visits/{visitId}/prescriptions", new
            {
                generalNotes = (string?)null,
                items = new[] { new { id = (Guid?)null, medicationName = "Augmentin 1 g", dosage = "قرص واحد", frequency = "كل 12 ساعة", duration = "7 أيام",
                    instructions = (string?)null, catalogCode = "augmentin-tab" } },
            }), HttpStatusCode.Created);
            await Task3.FinalizeAsync(w.DoctorClient, visitId);
            var next = await Task3.BookAsync(w.SalesClient, w.Patient.Id, w.Doctor.StaffId, await Task3.ClinicTomorrowNoonAsync(fixture), 45);

            // Twelve newer registrations: they lead the list, the newest first.
            var newer = new List<TestPatient>();
            var phones = new List<string>();
            for (var i = 0; i < 12; i++)
            {
                fixture.Factory.Clock.Advance(TimeSpan.FromMinutes(3));
                phones.Add("011" + Random.Shared.Next(10_000_000, 99_999_999));
                newer.Add(await PatientFixtures.RegisterAsync(w.SalesClient, phones[^1], $"مريض حديث {i} {Guid.NewGuid():N}"[..20]));
            }

            var first = await Http.JsonAsync(await w.SalesClient.GetAsync("/api/sales/patients/recent"));
            Assert.Equal(10, first.GetProperty("pageSize").GetInt32());
            var items = first.GetProperty("items").EnumerateArray().ToList();
            Assert.Equal(10, items.Count);
            Assert.Contains(items, p => p.Id() == newer[^1].Id); // the newest registration leads the first page

            // «عرض المزيد»: the next 10 continue the same order with no overlap. (Other test classes register patients concurrently in the
            // shared database, so the checks are on the global order and on the relative order of this test's own patients.)
            List<System.Text.Json.JsonElement> second = [];
            var consistent = false;
            for (var attempt = 0; attempt < 5; attempt++)
            {
                var one = (await Http.JsonAsync(await w.SalesClient.GetAsync("/api/sales/patients/recent?page=1&pageSize=10"))).GetProperty("items").EnumerateArray().ToList();
                second = (await Http.JsonAsync(await w.SalesClient.GetAsync("/api/sales/patients/recent?page=2&pageSize=10"))).GetProperty("items").EnumerateArray().ToList();
                var twenty = (await Http.JsonAsync(await w.SalesClient.GetAsync("/api/sales/patients/recent?page=1&pageSize=20"))).GetProperty("items").EnumerateArray()
                    .Select(p => p.Id()).ToList();
                if (twenty.SequenceEqual(one.Concat(second).Select(p => p.Id())))
                {
                    items = one;
                    consistent = true; // page 1 + page 2 (10 + 10) are exactly the first 20, in order
                    break;
                }
            }

            Assert.True(consistent, "«عرض المزيد» pages did not continue the first page");
            var total = (await Http.JsonAsync(await w.SalesClient.GetAsync("/api/sales/patients/recent"))).GetProperty("totalCount").GetInt32();
            Assert.Equal(Math.Min(10, total - 10), second.Count); // the next 10, or the rest when fewer remain
            Assert.Empty(items.Select(p => p.Id()).Intersect(second.Select(p => p.Id())));
            var times = items.Concat(second).Select(p => p.GetProperty("registeredAt").GetDateTimeOffset()).ToList();
            Assert.Equal(times.OrderByDescending(t => t), times); // newest first across the two pages

            // In one wide page: this test's twelve registrations appear newest first, all before the patient registered earlier.
            var wide = (await Http.JsonAsync(await w.SalesClient.GetAsync("/api/sales/patients/recent?pageSize=50"))).GetProperty("items").EnumerateArray().ToList();
            var position = wide.Select((p, i) => (Id: p.Id(), i)).ToDictionary(x => x.Id, x => x.i);
            Assert.Equal(newer.AsEnumerable().Reverse().Select(p => p.Id), newer.Select(p => p.Id).OrderBy(id => position[id]));
            Assert.True(position[newer[0].Id] < position[w.Patient.Id]);
            Assert.All(newer, p => Assert.False(string.IsNullOrEmpty(wide[position[p.Id]].GetProperty("phone").GetString())));
            var withWork = wide[position[w.Patient.Id]];
            Assert.Equal(w.PatientPhone, withWork.GetProperty("phone").GetString());
            Assert.NotEqual(System.Text.Json.JsonValueKind.Null, withWork.GetProperty("lastVisitAt").ValueKind);
            var nextAppointment = withWork.GetProperty("nextAppointment");
            Assert.Equal(next.Id(), nextAppointment.Id());
            Assert.Equal("Scheduled", nextAppointment.GetProperty("status").GetString());
            Assert.Equal(45, nextAppointment.GetProperty("durationMinutes").GetInt32());
            Assert.Equal(1500m, withWork.Money("outstanding")); // the same figure as the patient balance
            Assert.Equal((await Task4.BalanceAsync(w.SalesClient, w.Patient.Id)).Money("outstanding"), withWork.Money("outstanding"));

            // Nothing clinical, no prescription, no Lab Cost, no CRM ownership in the list.
            var raw = first.GetRawText() + string.Join("\n", second.Concat(wide).Select(p => p.GetRawText()));
            foreach (var member in ClinicalMembers)
            {
                Assert.DoesNotContain(member, raw, StringComparison.OrdinalIgnoreCase);
            }

            Assert.DoesNotContain("ملاحظة-سريرية", raw, StringComparison.Ordinal);
            Assert.DoesNotContain("21.75", raw, StringComparison.Ordinal);
            Assert.DoesNotContain("Augmentin", raw, StringComparison.Ordinal);

            // Sales opens the patient from the list; a new registration is at once the newest.
            await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/patients/{withWork.Id()}"));
            fixture.Factory.Clock.Advance(TimeSpan.FromMinutes(3));
            var latest = await PatientFixtures.RegisterAsync(w.SalesClient, "012" + Random.Shared.Next(10_000_000, 99_999_999), "مريض جديد للتو");
            var afterRegistration = (await Http.JsonAsync(await w.SalesClient.GetAsync("/api/sales/patients/recent"))).GetProperty("items").EnumerateArray()
                .Select(p => p.Id()).ToList();
            Assert.Contains(latest.Id, afterRegistration);
            Assert.True(afterRegistration.IndexOf(latest.Id) < (afterRegistration.Contains(newer[^1].Id) ? afterRegistration.IndexOf(newer[^1].Id) : int.MaxValue));

            // Search still works by code, name and phone (the existing route).
            foreach (var query in new[] { latest.Code, "مريض جديد للتو", phones[0][..9] })
            {
                var found = await Http.JsonAsync(await w.SalesClient.PostAsync("/api/sales/patients/search", new { query, page = 1, pageSize = 25 }));
                Assert.True(found.GetProperty("totalCount").GetInt32() >= 1, query);
            }

            // Server-side: Doctor has no Sales list; paging bounds are enforced.
            await Http.ProblemAsync(await w.DoctorClient.GetAsync("/api/sales/patients/recent"), HttpStatusCode.Forbidden);
            await Http.ProblemAsync(await w.SalesClient.GetAsync("/api/sales/patients/recent?pageSize=51"), HttpStatusCode.BadRequest);
            await Http.ProblemAsync(await w.SalesClient.GetAsync("/api/sales/patients/recent?page=0"), HttpStatusCode.BadRequest);
            Assert.Equal(50, (await Http.JsonAsync(await w.SalesClient.GetAsync("/api/sales/patients/recent?pageSize=50"))).GetProperty("pageSize").GetInt32());
        }
        finally
        {
            fixture.Factory.Clock.Reset();
        }
    }
}
