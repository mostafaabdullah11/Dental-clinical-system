using System.Net;
using System.Text.Json;
using Clinic.IntegrationTests.Crm;
using Clinic.IntegrationTests.Infrastructure;
using Xunit;

namespace Clinic.IntegrationTests.Finance;

/// <summary>
/// Owner decision O45 (2026-12-01) — the cleaned history of the old daily sheet: read-only history rows with their source sheet + row, and
/// verified opening balances as LegacyBalance charges (no Visit, no Doctor). Collecting an opening balance works like any charge but never
/// creates a Doctor entitlement / earning, a Lab / Clinic distribution row or Sales commission. Manager-only import, idempotent, insert-only;
/// only patients of the O44 legacy import are accepted; Doctors never see the history.
/// </summary>
public sealed class LegacyHistoryTests(ApiFixture fixture)
{
    private const string Url = "/api/manager/finance/legacy-history";
    private const string Sha = "982eea66722014ad6e5b5fa56be9647dd29a82ac7102469d816d51b8347aa7a6";

    private static string Phone() => "011" + Random.Shared.Next(10_000_000, 99_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static string Sheet() => "الثلاثاء 13 يناير " + Guid.NewGuid().ToString("N")[..8]; // unique per test: source rows are globally unique

    private static async Task<Guid> LegacyPatientAsync(ApiClient manager)
    {
        var body = new
        {
            fullName = "مريض تاريخ قديم " + Guid.NewGuid().ToString("N")[..6], dateOfBirth = (string?)null, ageYearsRecorded = (int?)null, phone = Phone(),
            whatsapp = (string?)null, email = (string?)null, address = (string?)null, crmNotes = (string?)null,
        };
        return (await Http.JsonAsync(await manager.PostKeyedAsync("/api/manager/patients/legacy-import", body), HttpStatusCode.Created)).GetProperty("patient").Id();
    }

    private static object Entry(Guid patientId, string sheet, int row, decimal? cost, decimal? cash, decimal? remaining, string type = "Treatment") => new
    {
        patientId, sourceSheet = sheet, sourceRow = row, occurredOn = "2026-01-13", rowType = type, procedureText = "حشو", doctorLabel = "د. س",
        salesLabel = (string?)null, examFee = (string?)null, cash = M(cash), instapayCard = (string?)null, cost = M(cost), remaining = M(remaining),
    };

    private static string? M(decimal? amount) => amount?.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

    private static decimal Money(JsonElement e) => decimal.Parse(e.GetString()!, System.Globalization.CultureInfo.InvariantCulture);

    private static object Balance(Guid patientId, decimal amount) =>
        new { patientId, amount = M(amount), asOf = "2026-01-13", basis = "WrittenRemaining", sourceRefs = "sheet row 10" };

    [Fact]
    public async Task The_manager_imports_history_and_an_opening_balance_once_and_reception_collects_it_without_any_share()
    {
        using var manager = await fixture.ManagerAsync();
        var patient = await LegacyPatientAsync(manager);
        var sheet = Sheet();
        var body = new { sourceSha256 = Sha, entries = new[] { Entry(patient, sheet, 10, 1000m, 400m, 600m), Entry(patient, sheet, 11, null, 100m, null, "Payment") },
            openingBalances = new[] { Balance(patient, 500m) } };
        var key = Guid.NewGuid();

        var first = await Http.JsonAsync(await manager.PostKeyedAsync(Url, body, key));
        Assert.False(first.GetProperty("replayed").GetBoolean());
        Assert.Equal(2, first.GetProperty("entriesImported").GetInt32());
        Assert.Equal(1, first.GetProperty("openingBalancesImported").GetInt32());
        Assert.Equal(500m, Money(first.GetProperty("openingBalanceTotal")));

        // The same key: the same batch, nothing new. A new key with the same rows: everything is already there.
        Assert.True((await Http.JsonAsync(await manager.PostKeyedAsync(Url, body, key))).GetProperty("replayed").GetBoolean());
        var again = await Http.JsonAsync(await manager.PostKeyedAsync(Url, body, Guid.NewGuid()));
        Assert.Equal(0, again.GetProperty("entriesImported").GetInt32());
        Assert.Equal(2, again.GetProperty("entriesAlreadyPresent").GetInt32());
        Assert.Equal(1, again.GetProperty("openingBalancesAlreadyPresent").GetInt32());
        Assert.Equal(2, await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM finance.legacy_history_entries WHERE patient_id = '{patient}'"));
        Assert.Equal(1, await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM finance.patient_charges WHERE patient_id = '{patient}'"));

        // A different value for an imported source row / opening balance is refused, never silently changed.
        var changedRow = new { sourceSha256 = Sha, entries = new[] { Entry(patient, sheet, 10, 1000m, 450m, 550m) }, openingBalances = Array.Empty<object>() };
        Assert.Equal("legacy.source_row_conflict", (await Http.ProblemAsync(await manager.PostKeyedAsync(Url, changedRow), HttpStatusCode.Conflict)).Code());
        var changedBalance = new { sourceSha256 = Sha, entries = Array.Empty<object>(), openingBalances = new[] { Balance(patient, 450m) } };
        Assert.Equal("legacy.opening_balance_conflict", (await Http.ProblemAsync(await manager.PostKeyedAsync(Url, changedBalance), HttpStatusCode.Conflict)).Code());

        // Reception sees the opening balance as an ordinary outstanding charge and the history read-only.
        using var sales = await fixture.LoginAsync((await fixture.CreateSalesAsync(manager)).UserName);
        var balance = await Http.JsonAsync(await sales.GetAsync($"/api/sales/patients/{patient}/balance"));
        Assert.Equal(500m, Money(balance.GetProperty("outstanding")));
        var charge = Assert.Single(balance.GetProperty("charges").EnumerateArray());
        Assert.Equal("LegacyBalance", charge.GetProperty("kind").GetString());
        Assert.Equal("رصيد سابق (الشيت القديم)", charge.GetProperty("procedureName").GetString());
        Assert.Equal(JsonValueKind.Null, charge.GetProperty("visitId").ValueKind);
        Assert.Equal(JsonValueKind.Null, charge.GetProperty("treatingDoctor").ValueKind);
        var history = await Http.JsonAsync(await sales.GetAsync($"/api/sales/patients/{patient}/legacy-history"));
        Assert.Equal(2, history.GetProperty("entries").GetArrayLength());
        Assert.Equal(500m, Money(history.GetProperty("openingBalance").GetProperty("amount")));
        Assert.Equal(10, history.GetProperty("entries")[0].GetProperty("sourceRow").GetInt32());

        // Collecting it: a normal payment, no Doctor entitlement / earning, no Lab / Clinic distribution row.
        var chargeId = charge.Id();
        var paid = await sales.PostKeyedAsync("/api/sales/payments",
            new { patientId = patient, amount = "200.00", method = "Cash", allocations = new[] { new { chargeId, amount = "200.00" } } });
        Assert.Equal(HttpStatusCode.Created, paid.StatusCode);
        Assert.Equal(300m, Money((await Http.JsonAsync(await sales.GetAsync($"/api/sales/patients/{patient}/balance"))).GetProperty("outstanding")));
        // Every payment view handles a charge without a case / Doctor (regression: the Manager payments view returned 500).
        var salesHistory = await Http.JsonAsync(await sales.GetAsync($"/api/sales/patients/{patient}/payments"));
        Assert.Contains("رصيد سابق (الشيت القديم)", salesHistory.GetRawText());
        var managerPayments = await Http.JsonAsync(await manager.GetAsync("/api/manager/finance/payments"));
        Assert.Contains("رصيد سابق (الشيت القديم)", managerPayments.GetRawText());
        await Http.JsonAsync(await manager.GetAsync("/api/manager/finance/charges"));
        await Http.JsonAsync(await manager.GetAsync("/api/manager/finance/pending-entitlements"));

        foreach (var table in new[] { "finance.doctor_entitlements", "finance.revenue_distributions" })
        {
            Assert.Equal(0, await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM {table} WHERE charge_id = '{chargeId}'"));
        }

        Assert.Equal(0, await fixture.Database.ScalarAsync<long>($"""
            SELECT count(*) FROM finance.doctor_earnings er JOIN finance.payment_allocations a ON a.id = er.payment_allocation_id WHERE a.charge_id = '{chargeId}'
            """));
        Assert.Equal(0, await fixture.Database.ScalarAsync<long>($"""
            SELECT count(*) FROM payroll.sales_payroll_commission_items i JOIN finance.payment_allocations a ON a.id = i.payment_allocation_id
             WHERE a.charge_id = '{chargeId}'
            """));

        // The batch is audited with counts only.
        var audit = await fixture.Database.ScalarAsync<string>($"""
            SELECT new_value::text FROM audit.audit_log WHERE action = 'finance.legacy_history.imported' AND entity_id = '{first.GetProperty("batchId").GetString()}'
            """);
        Assert.Contains("\"entries\": 2", audit);
        Assert.DoesNotContain("مريض", audit);
    }

    [Fact]
    public async Task Only_the_manager_imports_only_legacy_patients_and_doctors_never_read_the_history()
    {
        using var manager = await fixture.ManagerAsync();
        var patient = await LegacyPatientAsync(manager);
        var body = new { sourceSha256 = Sha, entries = new[] { Entry(patient, Sheet(), 10, 300m, 300m, 0m) }, openingBalances = Array.Empty<object>() };

        using var sales = await fixture.LoginAsync((await fixture.CreateSalesAsync(manager)).UserName);
        using var doctor = await fixture.LoginAsync((await fixture.CreateDoctorAsync(manager)).UserName);
        using var moderator = await fixture.LoginAsync((await fixture.CreateModeratorAsync(manager)).UserName);
        foreach (var client in new[] { sales, doctor, moderator })
        {
            await Http.ProblemAsync(await client.PostKeyedAsync(Url, body), HttpStatusCode.Forbidden);
        }

        await Http.ProblemAsync(await doctor.GetAsync($"/api/sales/patients/{patient}/legacy-history"), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await moderator.GetAsync($"/api/sales/patients/{patient}/legacy-history"), HttpStatusCode.Forbidden);

        Assert.Contains("required", (await Http.ProblemAsync(await manager.PostAsync(Url, body), HttpStatusCode.BadRequest)).FieldCodes("Idempotency-Key"));

        // A patient registered normally (not from the old sheet) is refused.
        var ordinary = (await Http.JsonAsync(await manager.PostKeyedAsync("/api/manager/patients", new
        {
            fullName = "مريض عادي", dateOfBirth = (string?)null, ageYearsRecorded = 30, phone = Phone(), whatsapp = (string?)null, email = (string?)null,
            address = (string?)null, crmNotes = (string?)null,
        }), HttpStatusCode.Created)).GetProperty("patient").Id();
        var notLegacy = new { sourceSha256 = Sha, entries = new[] { Entry(ordinary, Sheet(), 10, 300m, 300m, 0m) }, openingBalances = Array.Empty<object>() };
        Assert.Equal("legacy.patient_not_legacy_import", (await Http.ProblemAsync(await manager.PostKeyedAsync(Url, notLegacy), (HttpStatusCode)422)).Code());

        // Validation: a negative amount, an unknown row type, a non-positive opening balance, a future date, a bad hash.
        var bad = new
        {
            sourceSha256 = "not-a-hash",
            entries = new[] { new { patientId = patient, sourceSheet = Sheet(), sourceRow = 1, occurredOn = "2026-01-13", rowType = "Guess", procedureText = (string?)null,
                doctorLabel = (string?)null, salesLabel = (string?)null, examFee = (string?)null, cash = (string?)"-5.00", instapayCard = (string?)null,
                cost = (string?)null, remaining = (string?)null } },
            openingBalances = new[] { new { patientId = patient, amount = "0.00", asOf = "2026-01-13", basis = "WrittenRemaining", sourceRefs = "x" } },
        };
        await Http.ProblemAsync(await manager.PostKeyedAsync(Url, bad), HttpStatusCode.BadRequest);
        var future = new { sourceSha256 = Sha, entries = new[] { new { patientId = patient, sourceSheet = Sheet(), sourceRow = 1, occurredOn = "2099-01-01",
            rowType = "Treatment", procedureText = (string?)null, doctorLabel = (string?)null, salesLabel = (string?)null, examFee = (string?)null,
            cash = (string?)null, instapayCard = (string?)null, cost = (string?)"100.00", remaining = (string?)"100.00" } }, openingBalances = Array.Empty<object>() };
        await Http.ProblemAsync(await manager.PostKeyedAsync(Url, future), HttpStatusCode.BadRequest);
        Assert.Equal(0, await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM finance.legacy_history_entries WHERE patient_id = '{patient}'"));
    }

    [Fact]
    public async Task The_database_keeps_the_history_insert_only_and_a_legacy_balance_always_backed_by_its_record()
    {
        using var manager = await fixture.ManagerAsync();
        var patient = await LegacyPatientAsync(manager);
        await Http.JsonAsync(await manager.PostKeyedAsync(Url, new { sourceSha256 = Sha, entries = new[] { Entry(patient, Sheet(), 10, 800m, 300m, 500m) },
            openingBalances = new[] { Balance(patient, 500m) } }));

        foreach (var table in new[] { "legacy_history_entries", "legacy_opening_balances", "legacy_import_batches" })
        {
            var where = table == "legacy_import_batches" ? "true" : $"patient_id = '{patient}'";
            Assert.NotNull(await fixture.Database.TryExecuteAsync($"DELETE FROM finance.{table} WHERE {where}", "clinic_app")); // no DELETE grant
            Assert.Equal("23514", await fixture.Database.TryExecuteAsync($"DELETE FROM finance.{table} WHERE {where}"));        // guard, even for the owner
            Assert.Equal("23514", await fixture.Database.TryExecuteAsync($"UPDATE finance.{table} SET id = id WHERE {where}"));
        }

        // A LegacyBalance charge without its record, or with a Visit / Doctor / discount, cannot be committed.
        Assert.Equal("23514", await fixture.Database.TryExecuteAsync($"""
            SET CONSTRAINTS ALL IMMEDIATE;
            INSERT INTO finance.patient_charges (id, patient_id, charge_kind, original_price, discount_amount, charged_at)
            VALUES (gen_random_uuid(), '{patient}', 'LegacyBalance', 100, 0, now());
            """));
        Assert.Equal("23514", await fixture.Database.TryExecuteAsync($"""
            INSERT INTO finance.patient_charges (id, patient_id, charge_kind, original_price, discount_amount, charged_at, performing_doctor_id)
            VALUES (gen_random_uuid(), '{patient}', 'LegacyBalance', 100, 0, now(), gen_random_uuid());
            """));
        // Treatment / Consultation charges still need their Visit.
        Assert.Equal("23514", await fixture.Database.TryExecuteAsync($"""
            INSERT INTO finance.patient_charges (id, patient_id, charge_kind, original_price, discount_amount, charged_at)
            VALUES (gen_random_uuid(), '{patient}', 'Consultation', 100, 0, now());
            """));

        // The independent integrity checks (backup / restore drill) know the new invariants and find nothing wrong.
        var checks = await fixture.Database.ColumnAsync(
            "SELECT check_name || '=' || violations FROM (" + File.ReadAllText(Path.Combine(Platform.MigrationSafetyTests.RepositoryRoot(),
                "src", "Clinic.Persistence", "Operations", "integrity-checks.sql")).TrimEnd().TrimEnd(';') + ") c WHERE check_name LIKE 'legacy%'");
        Assert.Equal(["legacy_balance_distributed=0", "legacy_balance_record_mismatch=0"], checks.Order(StringComparer.Ordinal));
    }
}
