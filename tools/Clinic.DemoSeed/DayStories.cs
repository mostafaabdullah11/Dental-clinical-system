using System.Globalization;
using System.Text.Json;
using Npgsql;

namespace Clinic.DemoSeed;

/// <summary>
/// <c>days</c> (Owner decision 2026-11-14): three fixed clinic days — Thursday 12, Friday 13 (the main test day) and Saturday 14
/// November 2026 — added to an already seeded demo database, so the Sales home's per-Doctor tables, the Daily Sheet, the Doctor queue
/// and the Manager reports can be tried on one shared, realistic dataset. Everything goes through the real API in clinic order
/// (register → book → confirm → arrive → Visit → treat → finalize → pay), exactly like the main seed; nothing is inserted by SQL.
/// Synthetic people only (phones 0109913xxxx). Idempotent: the first step registers a sentinel patient whose CRM note becomes
/// «مكتملة» at the end; a second run finds it and does nothing, a half-finished run is refused (restore the backup instead).
/// Owner decision 2026-11-15: a second phase adds Sunday 15 November 2026 (see <c>DayStories.Sunday.cs</c>) with its own sentinel.
/// </summary>
internal static partial class DayStories
{
    private static readonly DateOnly D11 = new(2026, 11, 11), D12 = new(2026, 11, 12), D13 = new(2026, 11, 13), D14 = new(2026, 11, 14);
    private const string SentinelPhone = "01099130001";
    private const string InProgressNote = "بيانات تجريبية — أيام 12 و13 و14 نوفمبر (قيد التجهيز)";
    private const string CompleteNote = "بيانات تجريبية — أيام 12 و13 و14 نوفمبر (مكتملة)";

    private static readonly Dictionary<string, string> DoctorKeys = new(StringComparer.Ordinal)
    {
        ["doctor.demo"] = "demo", ["dr.hisham"] = "surgeon", ["dr.mona"] = "ortho", ["dr.sara"] = "gp2",
        ["dr.ahmed"] = "gp3", ["dr.yasmin"] = "gp4", ["dr.amr"] = "gp5", ["dr.nourhan"] = "gp6",
    };

    private static readonly Dictionary<string, string> SalesKeys = new(StringComparer.Ordinal)
    {
        ["sales.demo"] = "demo", ["sales.mohamed"] = "two", ["sales.heba"] = "three",
    };

    /// <summary>The Doctors who also work Friday 13 November (a Manager-published week; their standing hours are not changed).</summary>
    private static readonly string[] FridayDoctors = ["demo", "surgeon", "ortho", "gp3", "gp6"];

    /// <summary>How each new person reaches the clinic: registered by Reception, by the Moderator (assigned), or converted from a Lead.</summary>
    private enum Origin { Reception, Moderator, Lead }

    private sealed record Person(int Index, string Name, int BirthYear, string Phone, string Sales, Origin Origin);

    /// <summary>New synthetic patients of the three days. Several share «محمد» so name search returns more than one match.</summary>
    private static readonly Person[] People =
    [
        new(101, "منة الله محمد رضا", 1995, SentinelPhone, "demo", Origin.Reception),
        new(102, "محمد عبد الله سليم", 1987, "01099130002", "two", Origin.Lead),
        new(103, "خالد محمود عزت", 1979, "01099130003", "demo", Origin.Moderator),
        new(104, "يارا محمد فهمي", 1999, "01099130004", "demo", Origin.Lead),
        new(105, "سيف الدين أشرف", 1990, "01099130005", "two", Origin.Lead),
        new(106, "عادل حسن الشاذلي", 1966, "01099130006", "two", Origin.Moderator),
        new(107, "رحاب سمير ناصف", 1984, "01099130007", "demo", Origin.Reception),
        new(108, "أنس طارق جبر", 1997, "01099130008", "two", Origin.Moderator),
        new(109, "حنان فاروق عيد", 1972, "01099130009", "demo", Origin.Reception),
        new(110, "مريم أحمد الجندي", 2008, "01099130010", "two", Origin.Moderator),
        new(111, "عمر ياسين زكريا", 2010, "01099130011", "demo", Origin.Reception),
        new(112, "سعاد محمد البيومي", 1961, "01099130012", "two", Origin.Moderator),
        new(113, "إبراهيم رشدي حلاوة", 1958, "01099130013", "demo", Origin.Reception),
        new(114, "نادين وائل شكري", 1993, "01099130014", "two", Origin.Lead),
        new(115, "حازم عصام القرش", 1985, "01099130015", "demo", Origin.Moderator),
        new(116, "شروق مجدي عبد الحميد", 1998, "01099130016", "two", Origin.Reception),
        new(117, "مصطفى محمد عرفة", 1983, "01099130017", "demo", Origin.Lead),
        new(118, "ليلى كريم منصور", 1991, "01099130018", "two", Origin.Moderator),
        new(119, "وائل نبيل الصياد", 1976, "01099130019", "demo", Origin.Reception),
        new(120, "ريم ممدوح العطار", 2002, "01099130020", "two", Origin.Moderator),
        new(121, "جمال عبد الناصر حمدي", 1969, "01099130021", "demo", Origin.Reception),
        new(122, "دعاء سامي الطويل", 1989, "01099130022", "demo", Origin.Moderator),
        new(123, "أيمن فتحي الشريف", 1974, "01099130023", "two", Origin.Reception),
        new(124, "إسراء حمدي النمر", 2000, "01099130024", "demo", Origin.Moderator),
        new(125, "تامر رأفت حسونة", 1981, "01099130025", "two", Origin.Moderator),
    ];

    /// <summary>Returning patients of the main demo history (found by name; they must exist).</summary>
    private static readonly (int Index, string Name)[] Returning =
    [
        (201, "أحمد محمود السيد"), (202, "فاطمة علي حسن"), (203, "سلمى حسام الدين"), (204, "دينا رامي غنيم"),
        (205, "سمر جمال الدسوقي"), (206, "رنا محمد عوض"),
    ];

    public static async Task<int> RunAsync(string connection, string password)
    {
        var clock = new SeedClock();
        await using var host = new SeedHost(connection, clock);
        var time = new ClinicTime(TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo"), DateTimeOffset.UtcNow);
        var w = new World(host, clock, time, password, SeedEntry.ManagerUserName);

        var settings = await w.Manager.GetAsync("/api/manager/settings");
        if (!settings.Str("clinicName").EndsWith(Foundation.CompleteMarker, StringComparison.Ordinal))
        {
            throw new SeedException("The demo history is not present yet. Run 'seed' first; 'days' adds three days to a finished demo.");
        }

        var friday = await SentinelNoteAsync(connection, SentinelPhone);
        var sunday = await SentinelNoteAsync(connection, SundaySentinelPhone);
        if (friday is not (null or CompleteNote))
        {
            throw new SeedException($"A previous 'days' run did not finish (sentinel note: «{friday}»). Restore the database backup taken before it, then run again.");
        }

        if (sunday is not (null or SundayCompleteNote or SundayPaymentsCompleteNote))
        {
            throw new SeedException($"A previous 'days' run did not finish Sunday 15 November (sentinel note: «{sunday}»). Restore the database backup taken before it, then run again.");
        }

        if (friday == CompleteNote && sunday == SundayPaymentsCompleteNote)
        {
            Console.WriteLine("The days of 12–15 November 2026 are already present (sentinel patients found). Nothing to do.");
            return 0;
        }

        await LoadStaffAsync(w);
        if (friday is null)
        {
            var plan = new Plan(clock);
            Register(plan, w);
            Console.WriteLine($"Playing {plan.Count} scripted steps (11–13 November 2026) through the real API …");
            await plan.RunAsync(Console.WriteLine);
            await CheckLedgerAsync(connection);
        }
        else
        {
            Console.WriteLine("The days of 12–14 November 2026 are already present (sentinel patient found).");
        }

        if (sunday is null)
        {
            EnsureSundayIsPast(time);
            var plan = new Plan(clock);
            RegisterSunday(plan, w);
            Console.WriteLine($"Playing {plan.Count} scripted steps (14–15 November 2026) through the real API …");
            await plan.RunAsync(Console.WriteLine);
            await CheckLedgerAsync(connection);
        }

        if (sunday != SundayPaymentsCompleteNote)
        {
            EnsureSundayIsPast(time);
            var plan = new Plan(clock);
            RegisterSundayPayments(plan, w);
            Console.WriteLine($"Playing {plan.Count} scripted steps (15 November 2026, installment payments) through the real API …");
            await plan.RunAsync(Console.WriteLine);
            await CheckLedgerAsync(connection);
        }

        foreach (var (key, value) in w.Stats.OrderBy(s => s.Key, StringComparer.Ordinal))
        {
            Console.WriteLine($"  {key,-34} {value}");
        }

        return 0;
    }

    private static async Task CheckLedgerAsync(string connection)
    {
        await using var check = new NpgsqlConnection(connection);
        var results = await Clinic.Persistence.Operations.OperationalChecks.RunIntegrityAsync(check, CancellationToken.None);
        var broken = results.Where(r => r.Violations > 0).ToList();
        if (broken.Count > 0)
        {
            throw new SeedException("Ledger integrity check failed: " + string.Join(", ", broken.Select(r => $"{r.Check}={r.Violations}")));
        }

        Console.WriteLine($"Ledger integrity: {results.Count} checks, 0 violations.");
    }

    /// <summary>A sentinel patient's CRM note, or null when that phase was never added (read-only, as the application role).</summary>
    private static async Task<string?> SentinelNoteAsync(string connection, string phone)
    {
        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT coalesce(crm_notes, '') FROM patients.patient_contacts WHERE phone = @p LIMIT 1", db);
        command.Parameters.AddWithValue("p", phone);
        return await command.ExecuteScalarAsync() as string;
    }

    private static async Task LoadStaffAsync(World w)
    {
        foreach (var d in (await w.Manager.GetAsync("/api/manager/staff/doctors")).Items())
        {
            if (d.TryGetProperty("userName", out var u) && u.GetString() is { } user && DoctorKeys.TryGetValue(user, out var key) && d.GetProperty("isActive").GetBoolean())
            {
                w.Doctors[key] = new StaffRef(d.Id(), d.GuidOf("userId"), user, d.Str("fullName"));
            }
        }

        foreach (var s in (await w.Manager.GetAsync("/api/manager/staff/sales-employees")).Items())
        {
            if (s.TryGetProperty("userName", out var u) && u.GetString() is { } user && SalesKeys.TryGetValue(user, out var key) && s.GetProperty("isActive").GetBoolean())
            {
                w.Sales[key] = new StaffRef(s.Id(), s.GuidOf("userId"), user, s.Str("fullName"));
            }
        }

        foreach (var category in (await w.Manager.GetAsync("/api/manager/expense-categories")).Items())
        {
            w.ExpenseCategories[category.Str("name")] = category.Id();
        }

        var missing = FridayDoctors.Concat(SundayDoctors).Distinct().Where(k => !w.Doctors.ContainsKey(k))
            .Concat(new[] { "demo", "two" }.Where(k => !w.Sales.ContainsKey(k))).ToList();
        if (missing.Count > 0)
        {
            throw new SeedException($"The demo staff is incomplete (missing or inactive: {string.Join(", ", missing)}).");
        }
    }

    private static void Register(Plan plan, World w)
    {
        DateTimeOffset T(DateOnly d, int h, int m = 0) => w.Time.At(d, h, m);

        // ——— Wednesday 11: the sentinel first, the Friday availability, the people and the bookings ———
        RegisterPerson(plan, w, People[0], T(D11, 8, 0));
        plan.At(T(D11, 8, 30), "publish Friday 13 November availability", async () =>
        {
            foreach (var key in FridayDoctors)
            {
                await PublishFridayAsync(w, w.Doctor(key));
            }
        });

        var minute = 0;
        foreach (var person in People.Skip(1).Where(p => p.Index is not (109 or 121)))
        {
            RegisterPerson(plan, w, person, T(D11, 10, 0).AddMinutes(minute += 3)); // leads start 90 minutes earlier, after the sentinel
        }

        RegisterPerson(plan, w, People.Single(p => p.Index == 109), T(D13, 14, 50)); // walks in on Friday and is booked there and then
        RegisterPerson(plan, w, People.Single(p => p.Index == 121), T(D13, 18, 10)); // walks in without any appointment

        foreach (var (index, name) in Returning)
        {
            plan.At(T(D11, 8, 10), $"find returning patient {index}", async () =>
            {
                var found = await w.SalesSession("demo").PostAsync("/api/sales/patients/search", new { query = name, page = 1, pageSize = 10 });
                var match = found.Items().FirstOrDefault(p => p.Str("fullName") == name);
                if (match.ValueKind != JsonValueKind.Object)
                {
                    throw new SeedException($"Returning demo patient «{name}» was not found; run the main 'seed' first.");
                }

                w.Patients[index] = new PatientRef(match.Id(), match.Str("patientCode"), name, index);
            }, provides: [World.PatientKey(index)]);
        }

        // Lead A: assigned, called once (no answer), never booked, never came — no commission, no patient.
        plan.At(T(D12, 10, 0), "lead never arrived (A)", async () =>
        {
            var lead = await w.Moderator.PostAsync("/api/moderator/leads",
                new { name = "هالة صبري عوض", phone = "01099130026", salesEmployeeId = w.SalesStaff("two").StaffId });
            await w.SalesSession("two").PostAsync($"/api/sales/leads/{lead.Id()}/contacts",
                new { outcome = "NoAnswer", notes = "لم ترد — إعادة الاتصال", nextFollowUpDate = "2026-11-15" });
            w.Bump("days: leads never converted");
        });

        // ——— Thursday 12 (smaller day) ———
        var crown = new VisitScript(plan, w, 112, "gp3", "two") // Fixed Prosthetics with a 5-month plan; the first part paid today
            .Book(T(D11, 11, 0), T(D12, 12, 0), 60, "تركيب تاج زيركون").Confirm(T(D11, 18, 0)).Arrive(T(D12, 11, 55)).Start(T(D12, 12, 2))
            .Notes(T(D12, 12, 5), "تحضير ضرس علوي لتاج زيركون وأخذ الطبعة.")
            .Treat(T(D12, 12, 15), "FixedProsthetics", "5000.00", ["24"], new { material = "Zirconia" })
            .FixedLab(T(D12, 12, 20), "1500.00")
            .InstallmentMonths(T(D12, 12, 25), 5)
            .Finalize(T(D12, 12, 50))
            .Pay(T(D12, 12, 55), 1000m);
        new VisitScript(plan, w, 122, "demo", "demo")
            .Book(T(D11, 11, 10), T(D12, 11, 0), 30, "حشو").Confirm(T(D11, 18, 5)).Arrive(T(D12, 10, 50)).Start(T(D12, 11, 1))
            .Treat(T(D12, 11, 10), "Filling", "600.00", ["15"], Details("filling_type=Composite;composite_zone=Posterior"))
            .Finalize(T(D12, 11, 30)).Pay(T(D12, 11, 35), 600m, "Visa");
        new VisitScript(plan, w, 123, "surgeon", "two") // treated Thursday, nothing paid: collected as an old balance on Friday
            .Book(T(D11, 11, 20), T(D12, 13, 0), 45, "خلع ضرس").Confirm(T(D11, 18, 10)).Arrive(T(D12, 12, 50)).Start(T(D12, 13, 2))
            .Treat(T(D12, 13, 10), "Extraction", "700.00", ["48"], Details("extraction_type=Surgical"))
            .Finalize(T(D12, 13, 40));
        new VisitScript(plan, w, 124, "demo", "demo").Book(T(D11, 11, 30), T(D12, 17, 0), 30, "كشف").Confirm(T(D11, 18, 15)).SetStatus(T(D12, 18, 0), "NoShow");
        plan.At(T(D12, 15, 0), "Thursday expense", async () =>
        {
            await w.SalesSession("demo").PostAsync("/api/sales/expenses", new { categoryId = w.ExpenseCategories["أدوية"], amount = "300.00", specification = "بنج أسنان" });
            w.Bump("days: expenses");
        });

        // ——— Friday 13: the main test day, five Doctors ———
        // Dr. Karim (the demo Doctor account)
        new VisitScript(plan, w, 101, "demo", "demo") // root canal + consultation; Cash + InstaPay, still partly owed
            .Book(T(D11, 12, 0), T(D13, 10, 0), 30, "كشف وعلاج عصب").Confirm(T(D12, 18, 0)).Arrive(T(D13, 9, 55)).Start(T(D13, 10, 2))
            .Notes(T(D13, 10, 5), "ألم شديد في الضرس السفلي الأيسر؛ بدء علاج العصب.", "150.00")
            .Treat(T(D13, 10, 15), "RootCanal", "2000.00", ["36"])
            .Finalize(T(D13, 10, 45)).Pay(T(D13, 10, 50), 1000m).Pay(T(D13, 10, 52), 500m, "InstaPay");
        new VisitScript(plan, w, 201, "demo", "demo") // returning patient, two procedures, Visa, fully paid
            .Book(T(D11, 12, 5), T(D13, 10, 45), 45, "حشو وتنظيف").Confirm(T(D12, 18, 2)).Arrive(T(D13, 10, 40)).Start(T(D13, 10, 50))
            .Treat(T(D13, 11, 0), "Filling", "800.00", ["16"], Details("filling_type=Composite;composite_zone=Posterior"))
            .Treat(T(D13, 11, 10), "ScalingCleaning", "450.00")
            .Finalize(T(D13, 11, 30)).PayAll(T(D13, 11, 35), "Visa");
        new VisitScript(plan, w, 102, "demo", "two") // Lead-sourced, consultation only, paid in cash (D)
            .Book(T(D11, 12, 10), T(D13, 12, 0), 30, "كشف واستشارة").Confirm(T(D12, 18, 4)).Arrive(T(D13, 11, 50)).Start(T(D13, 12, 3))
            .Notes(T(D13, 12, 6), "فحص عام واستشارة؛ لا يحتاج علاجاً الآن.", "150.00")
            .Finalize(T(D13, 12, 20)).PayAll(T(D13, 12, 25));
        new VisitScript(plan, w, 103, "demo", "demo").Book(T(D11, 12, 15), T(D13, 13, 0), 60, "علاج عصب — جلسة ثانية"); // booked, never confirmed
        new VisitScript(plan, w, 104, "demo", "demo") // Lead-sourced, arrived and waiting, nothing paid (C)
            .Book(T(D11, 12, 20), T(D13, 16, 0), 30, "كشف").Confirm(T(D12, 18, 6)).Arrive(T(D13, 15, 50));
        new VisitScript(plan, w, 105, "demo", "two").Book(T(D11, 12, 25), T(D13, 16, 30), 15, "متابعة").Confirm(T(D12, 18, 8)); // Lead, confirmed, never came (B)
        new VisitScript(plan, w, 202, "demo", "demo").Book(T(D11, 12, 30), T(D13, 17, 0), 30, "متابعة حشو").Confirm(T(D12, 18, 10)).SetStatus(T(D13, 18, 0), "NoShow");
        new VisitScript(plan, w, 121, "demo", "demo") // a direct walk-in: Visit without any appointment
            .Start(T(D13, 18, 30), fromAppointment: false)
            .Treat(T(D13, 18, 40), "ScalingCleaning", "450.00")
            .Finalize(T(D13, 19, 0)).PayAll(T(D13, 19, 5));

        // Dr. Hisham (surgery)
        new VisitScript(plan, w, 106, "surgeon", "two") // implant with its material cost; Cash + Visa, balance left
            .Book(T(D11, 12, 35), T(D13, 11, 0), 60, "زراعة").Confirm(T(D12, 18, 12)).Arrive(T(D13, 10, 55)).Start(T(D13, 11, 3))
            .Notes(T(D13, 11, 5), "زراعة ضرس سفلي بعد تقييم العظم.")
            .Treat(T(D13, 11, 15), "Implant", "8000.00", ["46"])
            .Implant(T(D13, 11, 25), boneGraft: true, membrane: false, procedureDate: "2026-11-13", healingMonths: 4)
            .FixedLab(T(D13, 11, 30), "2500.00")
            .Finalize(T(D13, 12, 0)).Pay(T(D13, 12, 5), 3000m).Pay(T(D13, 12, 7), 2000m, "Visa");
        new VisitScript(plan, w, 203, "surgeon", "demo") // returning patient, surgical extraction, InstaPay only
            .Book(T(D11, 12, 40), T(D13, 12, 30), 45, "خلع جراحي").Confirm(T(D12, 18, 14)).Arrive(T(D13, 12, 25)).Start(T(D13, 12, 35))
            .Treat(T(D13, 12, 45), "Extraction", "700.00", ["38"], Details("extraction_type=Surgical"))
            .Finalize(T(D13, 13, 15)).PayAll(T(D13, 13, 20), "InstaPay");
        new VisitScript(plan, w, 107, "surgeon", "demo").Book(T(D11, 12, 45), T(D13, 14, 0), 30, "كشف").Confirm(T(D12, 18, 16))
            .SetStatus(T(D12, 19, 0), "Cancelled", "المريضة مسافرة");
        new VisitScript(plan, w, 108, "surgeon", "two").Book(T(D11, 12, 50), T(D13, 16, 0), 45, "خلع ضرس العقل") // moved to Saturday
            .Reschedule(T(D12, 15, 30), T(D14, 16, 0), 45, "طلب المريض تأجيل الموعد");
        new VisitScript(plan, w, 109, "surgeon", "demo") // registered and booked on Friday, treated, nothing paid yet
            .Book(T(D13, 15, 0), T(D13, 17, 0), 30, "كشف").Confirm(T(D13, 15, 2)).Arrive(T(D13, 16, 55)).Start(T(D13, 17, 2))
            .Notes(T(D13, 17, 5), "كسر في الضرس العلوي؛ خلع بسيط.", "150.00")
            .Treat(T(D13, 17, 15), "Extraction", "700.00", ["17"], Details("extraction_type=Simple"))
            .Finalize(T(D13, 17, 40));

        // Dr. Mona (orthodontics): two monthly follow-ups paying their installment, one consultation, one booking
        OrthoFollowUp(plan, w, 205, T(D11, 12, 55), T(D13, 14, 0), "Cash");
        OrthoFollowUp(plan, w, 206, T(D11, 13, 0), T(D13, 14, 30), "InstaPay");
        new VisitScript(plan, w, 110, "ortho", "two")
            .Book(T(D11, 13, 5), T(D13, 15, 0), 45, "استشارة تقويم").Confirm(T(D12, 18, 18)).Arrive(T(D13, 14, 55)).Start(T(D13, 15, 3))
            .Notes(T(D13, 15, 10), "تقييم تقويم؛ صور وتحاليل قبل تحديد الخطة.", "200.00")
            .Finalize(T(D13, 15, 35)).PayAll(T(D13, 15, 40));
        new VisitScript(plan, w, 111, "ortho", "demo").Book(T(D11, 13, 10), T(D13, 15, 45), 30, "استشارة تقويم"); // booked, never confirmed

        // Dr. Ahmed: prosthetic try-in paying its installment, a removable denture, a Visit still in treatment, one confirmed
        new VisitScript(plan, w, 112, "gp3", "two").Book(T(D12, 13, 0), T(D13, 10, 0), 30, "تجربة التاج").Confirm(T(D12, 18, 20))
            .Arrive(T(D13, 9, 58)).Start(T(D13, 10, 5)).Notes(T(D13, 10, 8), "تجربة التاج وضبط الإطباق.").Finalize(T(D13, 10, 25));
        PayOutstanding(plan, w, 112, "two", T(D13, 10, 30), 1000m, "Visa", "prosthetic installment", requires: World.ChargeKey(112));
        new VisitScript(plan, w, 113, "gp3", "demo") // removable partial denture, 4-month plan, first part in cash
            .Book(T(D11, 13, 15), T(D13, 11, 30), 90, "طقم جزئي متحرك").Confirm(T(D12, 18, 22)).Arrive(T(D13, 11, 25)).Start(T(D13, 11, 35))
            .Notes(T(D13, 11, 40), "طقم جزئي سفلي مرن — أخذ الطبعة واختيار اللون.")
            .Treat(T(D13, 11, 50), "RemovableProsthetics", "3500.00", ["35", "36", "37"], new { type = "Partial", material = "FlexibleAcrylic" })
            .FixedLab(T(D13, 12, 0), "1200.00").InstallmentMonths(T(D13, 12, 5), 4)
            .Finalize(T(D13, 12, 40)).Pay(T(D13, 12, 45), 875m);
        new VisitScript(plan, w, 114, "gp3", "two") // Lead-sourced, with the Doctor now (In Treatment)
            .Book(T(D11, 13, 20), T(D13, 13, 30), 30, "حشو").Confirm(T(D12, 18, 24)).Arrive(T(D13, 13, 25)).Start(T(D13, 13, 35))
            .Treat(T(D13, 13, 45), "Filling", "800.00", ["26"], Details("filling_type=GIC"));
        new VisitScript(plan, w, 115, "gp3", "demo").Book(T(D11, 13, 25), T(D13, 16, 30), 30, "كشف").Confirm(T(D12, 18, 26));

        // Dr. Nourhan: Cash only, a refunded payment, a reversed payment, a cancellation and a no-show
        new VisitScript(plan, w, 116, "gp6", "two")
            .Book(T(D11, 13, 30), T(D13, 10, 30), 30, "خلع").Confirm(T(D12, 18, 28)).Arrive(T(D13, 10, 25)).Start(T(D13, 10, 32))
            .Treat(T(D13, 10, 40), "Extraction", "700.00", ["18"], Details("extraction_type=Simple"))
            .Finalize(T(D13, 11, 0)).PayAll(T(D13, 11, 5));
        new VisitScript(plan, w, 117, "gp6", "demo") // Lead-sourced root canal paid in full, part refunded by the Manager (F)
            .Book(T(D11, 13, 35), T(D13, 11, 30), 45, "علاج عصب").Confirm(T(D12, 18, 30)).Arrive(T(D13, 11, 25)).Start(T(D13, 11, 35))
            .Treat(T(D13, 11, 45), "RootCanal", "2000.00", ["46"])
            .Finalize(T(D13, 12, 20));
        PayAndCorrect(plan, w, 117, "demo", T(D13, 12, 25), 2000m, "Cash", refund: 500m, at: T(D13, 13, 30));
        new VisitScript(plan, w, 118, "gp6", "two") // filling: an InstaPay payment entered by mistake is reversed, then paid in cash
            .Book(T(D11, 13, 40), T(D13, 12, 30), 30, "حشو").Confirm(T(D12, 18, 32)).Arrive(T(D13, 12, 25)).Start(T(D13, 12, 33))
            .Treat(T(D13, 12, 40), "Filling", "800.00", ["21"], Details("filling_type=Composite;composite_zone=Anterior"))
            .Finalize(T(D13, 13, 0));
        PayAndCorrect(plan, w, 118, "two", T(D13, 13, 5), 800m, "InstaPay", refund: null, at: T(D13, 13, 40));
        PayOutstanding(plan, w, 118, "two", T(D13, 13, 45), 800m, "Cash", "payment after the reversal", requires: World.PaymentKey(118));
        new VisitScript(plan, w, 119, "gp6", "demo").Book(T(D11, 13, 45), T(D13, 15, 0), 30, "كشف").Confirm(T(D12, 18, 34))
            .SetStatus(T(D13, 14, 0), "Cancelled", "اعتذر المريض بالتليفون");
        new VisitScript(plan, w, 120, "gp6", "two").Book(T(D11, 13, 50), T(D13, 17, 30), 30, "تنظيف").Confirm(T(D12, 18, 36))
            .SetStatus(T(D13, 18, 30), "NoShow");

        // An older balance collected on Friday (patient 123 was treated on Thursday) — a payment-only row on the sheet
        PayOutstanding(plan, w, 123, "two", T(D13, 11, 15), 400m, "Cash", "old balance part 1", requires: World.ChargeKey(123));
        PayOutstanding(plan, w, 123, "two", T(D13, 16, 20), 300m, "InstaPay", "old balance part 2", requires: World.ChargeKey(123));

        // Friday's expenses (Reception and the Manager)
        plan.At(T(D13, 13, 0), "Friday expenses", async () =>
        {
            await w.SalesSession("demo").PostAsync("/api/sales/expenses",
                new { categoryId = w.ExpenseCategories["مواد تعقيم ومكافحة العدوى"], amount = "320.00", specification = "أكياس تعقيم ومطهرات" });
            await w.SalesSession("two").PostAsync("/api/sales/expenses",
                new { categoryId = w.ExpenseCategories["مسكنات"], amount = "95.00", specification = "Brufen 400 mg" });
            await w.Manager.PostAsync("/api/manager/expenses", new
            {
                expenseDate = "2026-11-13", categoryId = w.ExpenseCategories["مستلزمات طبية"], description = "جوانتيات وكمامات",
                amount = "1250.00", paymentMethodCode = "Cash", paidToVendor = "شركة المستلزمات الطبية", notes = (string?)null,
            });
            w.Bump("days: expenses", 3);
        });

        // ——— Saturday 14 (booked on Friday; the day itself is still ahead) ———
        new VisitScript(plan, w, 204, "gp3", "demo").Book(T(D13, 19, 10), T(D14, 12, 0), 30, "متابعة").Confirm(T(D13, 19, 30));
        new VisitScript(plan, w, 125, "demo", "two").Book(T(D13, 19, 15), T(D14, 13, 0), 45, "كشف وتنظيف");
        new VisitScript(plan, w, 111, "ortho", "demo").Book(T(D13, 19, 20), T(D14, 14, 30), 30, "تركيب تقويم — استشارة ثانية").Confirm(T(D13, 19, 35));

        // ——— The sentinel becomes «مكتملة»: a later run does nothing ———
        plan.At(T(D13, 21, 30), "days complete", async () =>
        {
            var sales = w.SalesSession("demo");
            var view = await sales.GetAsync($"/api/sales/patients/{w.Patients[101].Id}");
            await sales.PutAsync($"/api/sales/patients/{w.Patients[101].Id}/contact", new
            {
                phone = SentinelPhone, whatsapp = SentinelPhone, email = (string?)null, address = "مدينة نصر", crmNotes = CompleteNote,
            }, view.Str("contactVersion"));
        }, [World.PatientKey(101)]);
    }

    private static void RegisterPerson(Plan plan, World w, Person p, DateTimeOffset at)
    {
        var dateOfBirth = $"{p.BirthYear}-{1 + p.Index % 12:00}-{1 + p.Index * 7 % 27:00}";
        var notes = p.Index switch { 101 => InProgressNote, SundaySentinelIndex => SundayInProgressNote, _ => Cast.Marker };
        object Body() => new
        {
            fullName = p.Name, dateOfBirth, phone = p.Phone, whatsapp = p.Index % 2 == 0 ? p.Phone : null, email = (string?)null,
            address = "القاهرة", crmNotes = notes,
        };

        if (p.Origin == Origin.Lead)
        {
            plan.At(at.AddMinutes(-90), $"lead for patient {p.Index}", async () =>
            {
                var lead = await w.Moderator.PostAsync("/api/moderator/leads", new { name = (string?)null, phone = p.Phone, salesEmployeeId = w.SalesStaff(p.Sales).StaffId });
                var sales = w.SalesSession(p.Sales);
                await sales.PutAsync($"/api/sales/leads/{lead.Id()}/name", new { name = p.Name }, (await sales.GetAsync($"/api/sales/leads/{lead.Id()}")).Ver());
                await sales.PostAsync($"/api/sales/leads/{lead.Id()}/contacts", new { outcome = "Interested", notes = "مهتم ويريد الحجز", nextFollowUpDate = (string?)null });
                w.Facts[$"lead:{p.Index}"] = lead.Id();
                w.Bump("days: leads");
            });
            plan.At(at, $"convert lead {p.Index}", async () =>
            {
                var sales = w.SalesSession(p.Sales);
                var current = await sales.GetAsync($"/api/sales/leads/{w.Facts[$"lead:{p.Index}"]}");
                var converted = await sales.PostAsync($"/api/sales/leads/{current.Id()}/convert", Body(), current.Ver());
                w.Patients[p.Index] = new PatientRef(converted.GuidOf("patientId"), converted.Str("patientCode"), p.Name, p.Index);
                w.Bump("days: patients from leads");
            }, provides: [World.PatientKey(p.Index)]);
            return;
        }

        plan.At(at, $"register patient {p.Index}", async () =>
        {
            JsonElement created;
            if (p.Origin == Origin.Reception)
            {
                created = await w.SalesSession(p.Sales).PostAsync("/api/sales/patients", Body());
            }
            else
            {
                created = await w.Moderator.PostAsync("/api/moderator/patients",
                    new { fullName = p.Name, dateOfBirth, phone = p.Phone, salesEmployeeId = w.SalesStaff(p.Sales).StaffId });
            }

            var code = created.TryGetProperty("patientCode", out var c) ? c.GetString() ?? string.Empty : string.Empty;
            w.Patients[p.Index] = new PatientRef(created.Id(), code, p.Name, p.Index);
            w.Bump(p.Origin == Origin.Reception ? "days: patients (walk-in, by Reception)" : "days: patients (walk-in, by the Moderator)");
        }, provides: [World.PatientKey(p.Index)]);
    }

    /// <summary>The Doctor works Friday 13 November too: a published week (13–19) with Friday added and the standing hours kept.</summary>
    private static async Task PublishFridayAsync(World w, StaffRef doctor)
    {
        var standing = await w.Manager.GetAsync($"/api/manager/doctors/{doctor.StaffId}/working-hours");
        var ranges = new List<object> { new { date = "2026-11-13", start = "10:00", end = "14:00" }, new { date = "2026-11-13", start = "15:00", end = "20:00" } };
        for (var date = D13.AddDays(1); date <= D13.AddDays(6); date = date.AddDays(1))
        {
            foreach (var r in standing.GetProperty("ranges").EnumerateArray().Where(r => r.GetProperty("weekday").GetInt32() == (int)date.DayOfWeek))
            {
                ranges.Add(new { date = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), start = r.Str("start")[..5], end = r.Str("end")[..5] });
            }
        }

        var url = $"/api/manager/doctors/{doctor.StaffId}/availability/2026-11-13";
        var draft = await w.Manager.PutAsync(url, new { ranges });
        await w.Manager.PostAsync(url + "/publish", null, draft.Ver());
        w.Bump("days: Friday availability published");
    }

    /// <summary>An orthodontic monthly follow-up: booked, confirmed, arrived, a short Visit, then the next installment paid and applied.</summary>
    private static void OrthoFollowUp(Plan plan, World w, int patient, DateTimeOffset bookedAt, DateTimeOffset start, string method)
    {
        new VisitScript(plan, w, patient, "ortho", "demo").Book(bookedAt, start, 30, "متابعة تقويم").Confirm(bookedAt.AddHours(5))
            .Arrive(start.AddMinutes(-5)).Start(start.AddMinutes(2)).Notes(start.AddMinutes(5), "متابعة شهرية: تغيير الأربطة وتعليمات العناية.")
            .Finalize(start.AddMinutes(20));
        w.ScenarioStep(plan, start.AddMinutes(25), $"ortho installment {patient}", async () =>
        {
            var sales = w.SalesSession("demo");
            var cases = await sales.GetAsync($"/api/sales/orthodontic-cases?patientId={w.Patients[patient].Id}");
            var orthoCase = cases.Items().First(c => c.GetProperty("chargeEstablished").GetBoolean());
            var next = orthoCase.GetProperty("installments").EnumerateArray()
                .Where(i => i.GetProperty("isActive").GetBoolean() && Dec(i, "remaining") > 0).OrderBy(i => i.GetProperty("number").GetInt32()).First();
            var amount = Math.Min(Dec(next, "remaining"), Dec(orthoCase, "outstanding"));
            var payment = await sales.PostKeyedAsync("/api/sales/payments", new
            {
                patientId = w.Patients[patient].Id, amount = Json.Money(amount), method,
                allocations = new[] { new { chargeId = orthoCase.GuidOf("chargeId"), amount = Json.Money(amount) } },
            });
            var allocationId = payment.GetProperty("allocations").EnumerateArray().Single().GuidOf("allocationId");
            await sales.PostAsync($"/api/sales/orthodontic-cases/{orthoCase.GuidOf("treatmentCaseId")}/installment-payments",
                new { applications = new[] { new { allocationId, installmentId = next.Id(), amount = Json.Money(amount) } } });
            w.Bump("days: orthodontic installments paid");
            w.Bump("payments");
        }, [patient]);
    }

    /// <summary>A payment on the patient's oldest open charges (an earlier balance, a prosthetic installment, a correct re-payment).</summary>
    private static void PayOutstanding(Plan plan, World w, int patient, string salesKey, DateTimeOffset at, decimal amount, string method, string label,
        string requires)
    {
        w.ScenarioStep(plan, at, $"{label} {patient}", async () =>
        {
            var sales = w.SalesSession(salesKey);
            var balance = await sales.GetAsync($"/api/sales/patients/{w.Patients[patient].Id}/balance");
            var left = amount;
            var allocations = new List<object>();
            foreach (var charge in balance.GetProperty("charges").EnumerateArray().Where(c => Dec(c, "outstanding") > 0))
            {
                var take = Math.Min(left, Dec(charge, "outstanding"));
                if (take > 0)
                {
                    allocations.Add(new { chargeId = charge.Id(), amount = Json.Money(take) });
                    left -= take;
                }
            }

            await sales.PostKeyedAsync("/api/sales/payments", new { patientId = w.Patients[patient].Id, amount = Json.Money(amount), method, allocations });
            w.Bump("payments");
            w.Bump($"days: {label}");
        }, [patient], requires: [requires], provides: [World.PaymentKey(patient)]);
    }

    /// <summary>
    /// A payment of the Visit's charges, later corrected by the Manager: a partial refund of the allocation (<paramref name="refund"/>),
    /// or — when no refund amount is given — the reversal of a payment entered by mistake.
    /// </summary>
    private static void PayAndCorrect(Plan plan, World w, int patient, string salesKey, DateTimeOffset paidAt, decimal amount, string method, decimal? refund,
        DateTimeOffset at)
    {
        w.ScenarioStep(plan, paidAt, $"pay {patient} (to be corrected)", async () =>
        {
            var sales = w.SalesSession(salesKey);
            var balance = await sales.GetAsync($"/api/sales/patients/{w.Patients[patient].Id}/balance");
            // The whole amount goes to ONE charge that can take it. Charges finalized in the same Visit have no fixed order (UUIDv7
            // tie-break), so "the first open charge" was sometimes the smaller one and the payment was refused (exceeds outstanding).
            var charge = balance.GetProperty("charges").EnumerateArray().Where(c => Dec(c, "outstanding") >= amount)
                .OrderByDescending(c => Dec(c, "outstanding")).FirstOrDefault();
            if (charge.ValueKind != JsonValueKind.Object)
            {
                throw new SeedException($"No open charge of demo patient {patient} can take {amount:0.00}.");
            }

            var payment = await sales.PostKeyedAsync("/api/sales/payments", new
            {
                patientId = w.Patients[patient].Id, amount = Json.Money(amount), method,
                allocations = new[] { new { chargeId = charge.Id(), amount = Json.Money(amount) } },
            });
            w.Facts[$"payment:{patient}"] = payment.GuidOf("paymentId");
            w.Facts[$"allocation:{patient}"] = payment.GetProperty("allocations").EnumerateArray().Single().GuidOf("allocationId");
            w.Bump("payments");
        }, [patient], requires: [World.ChargeKey(patient)], provides: [World.PaymentKey(patient)]);

        w.ScenarioStep(plan, at, refund is null ? $"reversal {patient}" : $"refund {patient}", async () =>
        {
            var payment = w.Facts[$"payment:{patient}"];
            if (refund is { } part)
            {
                await w.Manager.PostKeyedAsync($"/api/manager/payments/{payment}/refund", new
                {
                    allocations = new[] { new { allocationId = w.Facts[$"allocation:{patient}"], amount = Json.Money(part) } },
                    creditAmount = "0.00", reason = "استرداد جزء من المبلغ بعد تعديل خطة العلاج",
                });
                w.Bump("days: refunds");
            }
            else
            {
                await w.Manager.PostKeyedAsync($"/api/manager/payments/{payment}/reversal", new { reason = "دفعة إنستاباي مسجلة بالخطأ" });
                w.Bump("days: payment reversals");
            }
        }, [patient], requires: [World.PaymentKey(patient)]);
    }

    private static Dictionary<string, string>? Details(string text) => text.Split(';')
        .Select(pair => pair.Split('='))
        .ToDictionary(kv => kv[0], kv => kv[1]);

    private static decimal Dec(JsonElement e, string property)
    {
        var value = e.GetProperty(property);
        return value.ValueKind == JsonValueKind.Number ? value.GetDecimal() : decimal.Parse(value.GetString()!, CultureInfo.InvariantCulture);
    }
}
