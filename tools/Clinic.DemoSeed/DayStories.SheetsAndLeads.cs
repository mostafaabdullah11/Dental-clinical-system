using System.Text.Json;
using Npgsql;

namespace Clinic.DemoSeed;

/// <summary>
/// <c>sheets-leads</c> (Owner decisions 2026-11-27): a small synthetic pack on top of a finished demo that shows the four changes of that
/// day with real records, played through the real API at PAST moments (nothing is dated after the run):
/// <list type="bullet">
/// <item>Leads registered on several days of two months — several on one day, by the Moderator (intake) and by Sales / Reception directly
/// (the new Crm.Leads.Create grant), phone-only and named, with follow-up dates and later contacts on other days than the registration, so
/// clicking a day of «عملائي المحتملون» visibly changes the list.</item>
/// <item>«مصاريف المعمل»: Fixed Prosthetics and Removable Prosthetics of د. كريم (doctor.demo), Fixed of د. سارة, Removable of د. ياسمين.</item>
/// <item>«مصاريف الزراعة»: Implants with «Crown», «Abutment», «Screw» of three Doctors (د. كريم, د. هشام, د. ياسمين), different values.</item>
/// </list>
/// Idempotent through the sentinel Lead (phone <see cref="SentinelLeadPhone"/>, its note says «قيد التجهيز» / «مكتملة»). Development data only.
/// </summary>
internal static partial class DayStories
{
    private const string SentinelLeadPhone = "01077500001";
    private const string PackInProgress = "بيانات تجريبية — حزمة العملاء والشيتات (قيد التجهيز)";
    private const string PackComplete = "بيانات تجريبية — حزمة العملاء والشيتات (مكتملة)";

    private static string PackPhone(int n) => $"0107750{n:0000}";

    private static readonly string[] UpperArch = ["11", "12", "13", "14", "15", "16", "17", "18", "21", "22", "23", "24", "25", "26", "27", "28"];

    public static async Task<int> RunSheetsAndLeadsAsync(string connection, string password)
    {
        var clock = new SeedClock();
        await using var host = new SeedHost(connection, clock);
        var time = new ClinicTime(TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo"), DateTimeOffset.UtcNow);
        var w = new World(host, clock, time, password, SeedEntry.ManagerUserName);

        var settings = await w.Manager.GetAsync("/api/manager/settings");
        if (!settings.Str("clinicName").EndsWith(Foundation.CompleteMarker, StringComparison.Ordinal))
        {
            throw new SeedException("The demo history is not present yet. Run 'seed' first; 'sheets-leads' adds a pack to a finished demo.");
        }

        var state = await SentinelLeadNoteAsync(connection);
        if (state == PackComplete)
        {
            Console.WriteLine($"The leads & sheets pack is already present (sentinel Lead {SentinelLeadPhone}). Nothing to do.");
            return 0;
        }

        if (state is not null)
        {
            throw new SeedException($"A previous 'sheets-leads' run did not finish (sentinel note: «{state}»). Restore the backup taken before it.");
        }

        await LoadStaffAsync(w);
        var plan = new Plan(clock);
        RegisterSheetsAndLeads(plan, w);
        Console.WriteLine($"Playing {plan.Count} scripted steps (leads over two months, lab and implant sheets) through the real API …");
        await plan.RunAsync(Console.WriteLine);
        await CheckLedgerAsync(connection);
        foreach (var (key, value) in w.Stats.OrderBy(s => s.Key, StringComparer.Ordinal))
        {
            Console.WriteLine($"  {key,-38} {value}");
        }

        return 0;
    }

    /// <summary>The sentinel Lead's note, or null when the pack was never added (read-only, as the application role).</summary>
    private static async Task<string?> SentinelLeadNoteAsync(string connection)
    {
        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT coalesce(notes, '') FROM crm.leads WHERE phone = @p LIMIT 1", db);
        command.Parameters.AddWithValue("p", SentinelLeadPhone);
        return await command.ExecuteScalarAsync() as string;
    }

    /// <summary>The <paramref name="days"/>-th working day before the clinic's today (the demo clinic is closed on Friday).</summary>
    private static DateOnly Back(ClinicTime time, int days) => WorkingDaysBefore(time.Today, days);

    /// <summary>
    /// The <paramref name="days"/>-th working day (not a Friday) before <paramref name="today"/>: distinct counts are distinct dates,
    /// strictly earlier as the count grows. Shifting a Friday onto Thursday instead made "2 days back" and "3 days back" the same
    /// Thursday on a Sunday, so a visit booked "the evening before" was booked after its own arrival and the pack failed.
    /// </summary>
    internal static DateOnly WorkingDaysBefore(DateOnly today, int days)
    {
        var day = today;
        for (var i = 0; i < days; i++)
        {
            day = day.AddDays(-1);
            if (day.DayOfWeek == DayOfWeek.Friday)
            {
                day = day.AddDays(-1);
            }
        }

        return day;
    }

    private static void RegisterSheetsAndLeads(Plan plan, World w)
    {
        DateTimeOffset On(int daysBack, int h, int m = 0) => w.Time.At(Back(w.Time, daysBack), h, m);
        string Date(DateOnly d) => Day(d);
        var today = w.Time.Today;

        // ——— Leads: two months, several per day, Moderator intake and Sales' own, phone-only and named ———
        var leads = new (int N, int DaysBack, int H, int M, string By, string Owner, string? Name, string? FollowUp, string? Notes)[]
        {
            (1, 40, 9, 30, "sales", "demo", "نادين حسام", null, PackInProgress), // the sentinel (registered first)
            (2, 40, 10, 15, "moderator", "demo", null, null, null),
            (3, 40, 12, 30, "moderator", "demo", "منى عادل", null, null),
            (4, 33, 11, 0, "sales", "demo", "كريم سامح", Date(Back(w.Time, 30)), "سأل عن تقويم الأسنان"),
            (5, 12, 10, 0, "sales", "demo", null, null, null),
            (6, 12, 13, 0, "moderator", "demo", "سلمى فاروق", null, null),
            (7, 12, 16, 0, "sales", "demo", "أحمد جلال", null, "اتصل بالعيادة يسأل عن الزراعة"),
            (8, 6, 11, 0, "sales", "two", "يوسف رمضان", Date(today.AddDays(3)), null),
            (9, 6, 12, 0, "sales", "demo", null, Date(today.AddDays(1)), null),
            (10, 1, 10, 0, "moderator", "two", null, null, null),
            (11, 1, 11, 30, "sales", "demo", "أحمد فتحي", Date(today.AddDays(4)), "يريد تبييض الأسنان"),
            (12, 1, 13, 0, "moderator", "demo", "هدى مصطفى", null, null),
        };
        foreach (var l in leads)
        {
            plan.At(On(l.DaysBack, l.H, l.M), $"lead {l.N} ({l.By})", async () =>
            {
                var phone = PackPhone(l.N);
                var lead = l.By == "moderator"
                    ? await w.Moderator.PostAsync("/api/moderator/leads", new { name = l.Name, phone, salesEmployeeId = w.SalesStaff(l.Owner).StaffId })
                    : await w.SalesSession(l.Owner).PostAsync("/api/sales/leads", new { phone, name = l.Name, notes = l.Notes, nextFollowUpDate = l.FollowUp });
                w.Facts[$"pack-lead:{l.N}"] = lead.Id();
                w.Bump(l.By == "moderator" ? "pack: leads by the Moderator" : "pack: leads created by Sales");
            }, provides: [$"pack-lead:{l.N}"]);
        }

        // Contacts on later days: the Lead stays under its REGISTRATION day.
        plan.At(On(35, 15, 0), "lead 3 contacted (no answer)", () => ContactAsync(w, 3, "demo", "NoAnswer", "لم يرد — سأعاود الاتصال", null),
            requires: ["pack-lead:3"]);
        plan.At(On(5, 17, 0), "lead 7 contacted (interested)", () => ContactAsync(w, 7, "demo", "Interested", "مهتم بالزراعة ويريد ميعاد كشف", Date(today.AddDays(2))),
            requires: ["pack-lead:7"]);
        plan.At(On(1, 18, 0), "lead 9 contacted (WhatsApp)", () => ContactAsync(w, 9, "demo", "WhatsAppSent", "أُرسلت الأسعار على واتساب", Date(today.AddDays(1))),
            requires: ["pack-lead:9"]);

        // ——— «مصاريف المعمل» and «مصاريف الزراعة»: real visits, finalized, some paid ———
        var people = new (int Index, string Name, int BirthYear, string Sales, int DaysBack)[]
        {
            (501, "تامر وجدي الحسيني", 1979, "demo", 5),
            (502, "نجلاء صبري عبد الله", 1964, "demo", 5),
            (503, "حازم شوقي البنا", 1985, "two", 5),
            (504, "إيمان رشاد يوسف", 1958, "two", 4),
            (505, "مروان عادل شاكر", 1976, "demo", 5),
            (506, "دعاء سمير حلمي", 1981, "two", 4),
            (507, "شريف ناجي سليم", 1969, "demo", 4),
        };
        foreach (var (p, i) in people.Select((p, i) => (p, i)))
        {
            plan.At(On(p.DaysBack, 9, i * 3), $"register pack patient {p.Index}", async () =>
            {
                var phone = PackPhone(100 + p.Index - 500);
                var created = await w.SalesSession(p.Sales).PostKeyedAsync("/api/sales/patients", new
                {
                    fullName = p.Name, dateOfBirth = $"{p.BirthYear}-{1 + p.Index % 12:00}-{1 + p.Index * 7 % 27:00}", phone,
                    whatsapp = phone, email = (string?)null, address = "القاهرة", crmNotes = Cast.Marker,
                });
                w.Patients[p.Index] = new PatientRef(created.Id(), created.TryGetProperty("patientCode", out var c) ? c.GetString() ?? string.Empty : string.Empty,
                    p.Name, p.Index);
                w.Bump("pack: patients (by Reception)");
            }, provides: [World.PatientKey(p.Index)]);
        }

        DateTimeOffset Booked(int daysBack, int m) => w.Time.At(Back(w.Time, daysBack + 1), 18, m); // booked the evening before

        // د. كريم (doctor.demo): a zirconia crown, a complete acrylic denture, an implant 1,500 / 1,000 / 500.
        new VisitScript(plan, w, 501, "demo", "demo")
            .Book(Booked(3, 0), On(3, 10, 0), 60, "تاج زيركون").Confirm(Booked(3, 30)).Arrive(On(3, 9, 55)).Start(On(3, 10, 2))
            .Treat(On(3, 10, 15), "FixedProsthetics", "4500.00", ["11"], new { material = "Zirconia" })
            .FixedLab(On(3, 10, 20), "1300.00").Finalize(On(3, 10, 50)).PayAll(On(3, 10, 55), "Cash");
        new VisitScript(plan, w, 505, "demo", "demo")
            .Book(Booked(3, 2), On(3, 11, 30), 60, "زراعة").Confirm(Booked(3, 32)).Arrive(On(3, 11, 25)).Start(On(3, 11, 32))
            .Treat(On(3, 11, 45), "Implant", "12000.00", ["36"])
            .Implant(On(3, 11, 50), boneGraft: false, membrane: false, procedureDate: Day(Back(w.Time, 3)), healingMonths: 3)
            .ImplantCosts(On(3, 11, 55), "1500.00", "1000.00", "500.00")
            .Finalize(On(3, 12, 20)).Pay(On(3, 12, 25), 5000m);
        new VisitScript(plan, w, 502, "demo", "demo")
            .Book(Booked(2, 0), On(2, 10, 0), 60, "طقم كامل").Confirm(Booked(2, 30)).Arrive(On(2, 9, 55)).Start(On(2, 10, 3))
            .Treat(On(2, 10, 20), "RemovableProsthetics", "5200.00", UpperArch, new { type = "Complete", material = "StandardAcrylic" })
            .FixedLab(On(2, 10, 25), "850.00").Finalize(On(2, 10, 55)).Pay(On(2, 11, 0), 2000m);

        // د. سارة: an E-max crown.
        new VisitScript(plan, w, 503, "gp2", "two")
            .Book(Booked(2, 4), On(2, 12, 0), 60, "تاج إي ماكس").Confirm(Booked(2, 34)).Arrive(On(2, 11, 55)).Start(On(2, 12, 2))
            .Treat(On(2, 12, 15), "FixedProsthetics", "5000.00", ["21"], new { material = "Emax" })
            .FixedLab(On(2, 12, 20), "1500.00").Finalize(On(2, 12, 50)).PayAll(On(2, 12, 55), "Visa");

        // د. هشام: an implant 2,000 / 1,200 / 600.
        new VisitScript(plan, w, 506, "surgeon", "two")
            .Book(Booked(1, 6), On(1, 11, 0), 60, "زراعة").Confirm(Booked(1, 36)).Arrive(On(1, 10, 55)).Start(On(1, 11, 3))
            .Treat(On(1, 11, 15), "Implant", "14000.00", ["46"])
            .Implant(On(1, 11, 25), boneGraft: true, membrane: false, procedureDate: Day(Back(w.Time, 1)), healingMonths: 4)
            .ImplantCosts(On(1, 11, 30), "2000.00", "1200.00", "600.00")
            .Finalize(On(1, 11, 55)).Pay(On(1, 12, 0), 6000m, "InstaPay");

        // د. ياسمين: a partial flexible denture and an implant 1,800 / 900 / 450.
        new VisitScript(plan, w, 504, "gp4", "two")
            .Book(Booked(1, 8), On(1, 10, 30), 45, "طقم جزئي مرن").Confirm(Booked(1, 38)).Arrive(On(1, 10, 25)).Start(On(1, 10, 32))
            .Treat(On(1, 10, 45), "RemovableProsthetics", "3800.00", ["14", "15", "16"], new { type = "Partial", material = "FlexibleAcrylic" })
            .FixedLab(On(1, 10, 50), "900.00").Finalize(On(1, 11, 10)).PayAll(On(1, 11, 15), "Cash");
        new VisitScript(plan, w, 507, "gp4", "demo")
            .Book(Booked(1, 10), On(1, 12, 0), 60, "زراعة").Confirm(Booked(1, 40)).Arrive(On(1, 11, 55)).Start(On(1, 12, 2))
            .Treat(On(1, 12, 15), "Implant", "11500.00", ["26"])
            .Implant(On(1, 12, 25), boneGraft: false, membrane: true, procedureDate: Day(Back(w.Time, 1)), healingMonths: 3)
            .ImplantCosts(On(1, 12, 30), "1800.00", "900.00", "450.00")
            .Finalize(On(1, 12, 55)).Pay(On(1, 13, 0), 4000m);

        // The pack is complete: the sentinel's note says so (the next run does nothing).
        plan.At(On(1, 19, 0), "leads & sheets pack complete", async () =>
        {
            var sales = w.SalesSession("demo");
            var lead = await sales.GetAsync($"/api/sales/leads/{w.Facts["pack-lead:1"]}");
            await sales.PutAsync($"/api/sales/leads/{lead.Id()}", new
            {
                name = lead.Str("name"), phone = lead.Str("phone"), source = (string?)null, interestedService = (string?)null, notes = PackComplete,
                nextFollowUpDate = (string?)null, status = lead.Str("status"),
            }, lead.Ver());
            w.Bump("pack: complete");
        }, requires: ["pack-lead:1"]);
    }

    private static async Task ContactAsync(World w, int n, string owner, string outcome, string notes, string? followUp)
    {
        await w.SalesSession(owner).PostAsync($"/api/sales/leads/{w.Facts[$"pack-lead:{n}"]}/contacts", new { outcome, notes, nextFollowUpDate = followUp });
        w.Bump("pack: lead contacts on later days");
    }
}
