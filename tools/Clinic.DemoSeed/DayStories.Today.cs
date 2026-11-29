using System.Globalization;
using System.Text.Json;

namespace Clinic.DemoSeed;

/// <summary>
/// <c>today</c> (Owner decision 2026-11-21, "new realistic demo data"): a connected clinic pack anchored to the clinic-local date the
/// command runs on — the previous working day (completed work, money, an overdue Lead follow-up, a new orthodontic case), today (every
/// appointment state, every procedure path, every payment kind, operating expenses, Leads at every stage) and the next working day
/// (bookings) — plus the <c>manager.demo</c> account. Everything goes through the real API in clinic order, like the other phases;
/// synthetic people only (phones <c>0109DDDnnnn</c>, DDD = the day of the year). Today's scripted work ends at 13:40, so the command
/// refuses to run before 13:45 Cairo (nothing is ever dated in the future); evening appointments stay open for hands-on testing.
/// Idempotent per date through its own sentinel patient; another date adds its own pack. Never touches anything but the demo database.
/// </summary>
internal static partial class DayStories
{
    public const string ManagerDemoUserName = "manager.demo";

    private sealed record TodayPack(DateOnly Prev, DateOnly Today, DateOnly Next, int DayOfYear)
    {
        public string Phone(int n) => $"0109{DayOfYear:000}{n:0000}";

        public string SentinelPhone => Phone(1);

        public string InProgress => $"بيانات تجريبية — يوم {Today:yyyy-MM-dd} (قيد التجهيز)";

        public string Complete => $"بيانات تجريبية — يوم {Today:yyyy-MM-dd} (مكتملة)";

        public string SheetsInProgress => $"بيانات تجريبية — يوم {Today:yyyy-MM-dd} (شيتات المعمل والزراعة قيد التجهيز)";

        public string CompleteWithSheets => $"بيانات تجريبية — يوم {Today:yyyy-MM-dd} (مكتملة مع شيتات المعمل والزراعة)";
    }

    private static DateOnly WorkingDay(DateOnly from, int step)
    {
        var day = from.AddDays(step);
        return day.DayOfWeek == DayOfWeek.Friday ? day.AddDays(step) : day; // the demo clinic's weekly day off
    }

    /// <param name="anchor">The moment whose clinic date the pack is built for (default: now). Tests pass a past moment so the pack never
    /// depends on the time of day the suite runs at.</param>
    public static async Task<int> RunTodayAsync(string connection, string password, DateTimeOffset? anchor = null)
    {
        var clock = new SeedClock();
        await using var host = new SeedHost(connection, clock);
        var time = new ClinicTime(TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo"), anchor ?? DateTimeOffset.UtcNow);
        var w = new World(host, clock, time, password, SeedEntry.ManagerUserName);

        var settings = await w.Manager.GetAsync("/api/manager/settings");
        if (!settings.Str("clinicName").EndsWith(Foundation.CompleteMarker, StringComparison.Ordinal))
        {
            throw new SeedException("The demo history is not present yet. Run 'seed' first; 'today' adds a day pack to a finished demo.");
        }

        await EnsureManagerDemoAsync(w, host, clock, password);

        var pack = new TodayPack(WorkingDay(time.Today, -1), time.Today, WorkingDay(time.Today, 1), time.Today.DayOfYear);
        var state = await SentinelNoteAsync(connection, pack.SentinelPhone);
        if (state == pack.CompleteWithSheets)
        {
            Console.WriteLine($"The day pack of {pack.Today:yyyy-MM-dd} is already present (sentinel {pack.SentinelPhone}). Nothing to do.");
            return 0;
        }

        if (state is not null && state != pack.Complete)
        {
            throw new SeedException($"A previous 'today' run for {pack.Today:yyyy-MM-dd} did not finish (sentinel note: «{state}»). Restore the backup taken before it.");
        }

        if (DateTimeOffset.UtcNow < time.At(pack.Today, 13, 45))
        {
            throw new SeedException($"Today's pack is scripted up to 13:40 (Cairo). Run 'today' after 13:45 so no record is dated in the future.");
        }

        await LoadStaffAsync(w);
        if (state is null)
        {
            var plan = new Plan(clock);
            RegisterToday(plan, w, pack);
            Console.WriteLine($"Playing {plan.Count} scripted steps ({pack.Prev:yyyy-MM-dd} → {pack.Next:yyyy-MM-dd}) through the real API …");
            await plan.RunAsync(Console.WriteLine);
            await CheckLedgerAsync(connection);
        }

        // Second phase (Owner decision 2026-11-21, the complete lab / implant sheets) — also added to a pack finished before it existed.
        var sheets = new Plan(clock);
        RegisterTodaySheets(sheets, w, pack);
        Console.WriteLine($"Playing {sheets.Count} scripted steps ({pack.Today:yyyy-MM-dd}, implants of more Doctors) through the real API …");
        await sheets.RunAsync(Console.WriteLine);
        await CheckLedgerAsync(connection);
        foreach (var (key, value) in w.Stats.OrderBy(s => s.Key, StringComparer.Ordinal))
        {
            Console.WriteLine($"  {key,-38} {value}");
        }

        return 0;
    }

    /// <summary>
    /// Owner decision 2026-11-21: a dedicated Manager demo login. Created once through the existing user management (role MANAGER, no new
    /// role or permission); when it exists, it is reused and — only if the demo password no longer works — given the demo password again
    /// with the Manager's existing «new password» action. Development database only (the guard refuses anything else).
    /// </summary>
    private static async Task EnsureManagerDemoAsync(World w, SeedHost host, SeedClock clock, string password)
    {
        var users = (await w.Manager.GetAsync("/api/manager/users")).EnumerateArray().ToList();
        var existing = users.FirstOrDefault(u => u.Str("userName") == ManagerDemoUserName);
        if (existing.ValueKind != JsonValueKind.Object)
        {
            await w.Manager.PostAsync("/api/manager/users", new { userName = ManagerDemoUserName, password, role = "MANAGER" });
            Console.WriteLine($"Created the Manager demo account «{ManagerDemoUserName}».");
        }
        else if (existing.Str("role") != "MANAGER")
        {
            throw new SeedException($"«{ManagerDemoUserName}» exists with the role {existing.Str("role")}; it is left untouched.");
        }
        else
        {
            try
            {
                await new ApiSession(host, clock, ManagerDemoUserName, password).GetAsync("/api/me");
                Console.WriteLine($"The Manager demo account «{ManagerDemoUserName}» already exists and signs in.");
                return;
            }
            catch (SeedException)
            {
                await w.Manager.PostAsync($"/api/manager/users/{existing.Id()}/password", new { newPassword = password });
                Console.WriteLine($"Set the demo password again on «{ManagerDemoUserName}».");
            }
        }

        var me = await new ApiSession(host, clock, ManagerDemoUserName, password).GetAsync("/api/me");
        if (me.Str("role") != "MANAGER")
        {
            throw new SeedException($"«{ManagerDemoUserName}» signed in without the Manager role.");
        }
    }

    private static readonly (int Index, string Name, int BirthYear, string Sales, string How)[] TodayPeople =
    [
        (401, "رحمة عبد الفتاح زيدان", 1993, "demo", "history"), // the sentinel
        (402, "محمد إسماعيل الحناوي", 1985, "demo", "lead"),
        (403, "نجلاء شوقي عبد العال", 1979, "two", "history"),
        (404, "يوسف طارق الدمرداش", 2003, "demo", "reception"),
        (405, "سهام فاروق بدوي", 1960, "two", "moderator"),
        (406, "عبد الله محمد الصاوي", 1972, "demo", "history"),
        (407, "هدى ممدوح القصاص", 1988, "two", "reception"),
        (408, "أحمد كمال مرعي", 1969, "demo", "lead"),
        (409, "ريهام سعيد حجازي", 1997, "two", "history"),
        (410, "مصطفى عادل الجيار", 1981, "demo", "moderator"),
        (411, "فاطمة الزهراء حمدي", 1990, "demo", "history"),
        (412, "كريم أشرف الفخراني", 1995, "two", "reception"),
        (413, "إيناس رضا مطاوع", 1976, "demo", "lead"),
        (414, "خالد سمير البرعي", 1966, "two", "reception"),
        (415, "منار وليد عاشور", 2001, "demo", "history"),
        (416, "سيد محمود الشرقاوي", 1958, "two", "moderator"),
        (417, "دينا أيمن الطوخي", 1992, "demo", "reception"),
        (418, "عمر حسام الشيمي", 1987, "two", "lead"),
        (419, "آية محمد السنباطي", 1999, "demo", "reception"),
        (420, "محمود صلاح عبد الغني", 1974, "two", "history"),
        (421, "سارة جمال الحسيني", 1994, "demo", "reception"),
        (422, "حسن عبد الرازق موسى", 1963, "two", "moderator"),
        (423, "مي إبراهيم الرفاعي", 1986, "demo", "reception"),
        (424, "طارق مدحت الكيلاني", 1977, "two", "lead"),
        (425, "نورا عصام الهواري", 2000, "demo", "reception"),
        (426, "وليد سامي عبيد", 1983, "two", "history"),
        (427, "شيرين محمد العزبي", 1991, "demo", "reception"),
        (428, "إسلام فتحي النجدي", 1998, "two", "reception"),
    ];

    private static void RegisterToday(Plan plan, World w, TodayPack d)
    {
        DateTimeOffset P(int h, int m = 0) => w.Time.At(d.Prev, h, m);
        DateTimeOffset T(int h, int m = 0) => w.Time.At(d.Today, h, m);
        DateTimeOffset N(int h, int m = 0) => w.Time.At(d.Next, h, m);
        var booked = P(17, 0);
        var confirmed = P(19, 0);
        DateTimeOffset NextBooking() => booked = booked.AddMinutes(2);
        DateTimeOffset NextConfirmation() => confirmed = confirmed.AddMinutes(1);

        // ——— The previous working day: registrations (with and without Medical History), Leads, and finished work ———
        var minute = 0;
        foreach (var p in TodayPeople)
        {
            RegisterTodayPerson(plan, w, d, p, p.Index == 401 ? P(6, 30) : P(7, 0).AddMinutes(minute += 2)); // all before the first booking (08:20)
        }

        foreach (var (index, query, name) in new[] { (202, "فاطمة علي حسن", "فاطمة علي حسن"), (101, "01099130001", "منة الله محمد رضا") })
        {
            plan.At(P(8, 5), $"find returning patient {index}", async () =>
            {
                var found = await w.SalesSession("demo").PostAsync("/api/sales/patients/search", new { query, page = 1, pageSize = 10 });
                var match = found.Items().FirstOrDefault(p => p.Str("fullName") == name);
                if (match.ValueKind != JsonValueKind.Object)
                {
                    throw new SeedException($"Returning demo patient «{name}» was not found; run the main 'seed' and 'days' first.");
                }

                w.Patients[index] = new PatientRef(match.Id(), match.Str("patientCode"), name, index);
            }, provides: [World.PatientKey(index)]);
        }

        // Finished work of the previous day (it feeds today's balances, installments and the Daily Sheet's earlier day).
        new VisitScript(plan, w, 403, "gp2", "two") // complete upper denture: «مصاريف معمل» 1,800, a 3-month plan, part paid in cash
            .Book(P(8, 20), P(10, 0), 60, "طقم كامل علوي").Confirm(P(8, 25)).Arrive(P(9, 55)).Start(P(10, 2))
            .Notes(P(10, 5), "طقم كامل علوي — أخذ الطبعة واختيار اللون.")
            .Treat(P(10, 15), "RemovableProsthetics", "4500.00", ["11", "12", "13", "14", "15", "16", "17", "21", "22", "23", "24", "25", "26", "27"],
                new { type = "Complete", material = "StandardAcrylic" })
            .FixedLab(P(10, 20), "1800.00").InstallmentMonths(P(10, 25), 3)
            .Finalize(P(10, 55)).Pay(P(11, 0), 1500m);
        var orthoStart = new VisitScript(plan, w, 409, "ortho", "two") // a new orthodontic case; the deposit by InstaPay
            .Book(P(8, 30), P(15, 0), 45, "تركيب تقويم").Confirm(P(8, 35)).Arrive(P(14, 55)).Start(P(15, 3));
        w.ScenarioStep(plan, P(15, 10), "ortho case 409", async () =>
        {
            await w.DoctorSession("ortho").PostAsync($"/api/doctor/visits/{orthoStart.Visit.Id()}/orthodontic-cases", new
            {
                areas = new[] { "UpperArch", "LowerArch" }, applianceType = (string?)null, grossTotalPrice = "22000.00", depositAmount = "4000.00",
                numberOfMonths = 12,
            });
            w.Bump("today: orthodontic cases started");
        }, [409]);
        orthoStart.Notes(P(15, 20), "تركيب تقويم ثابت للفكين وشرح تعليمات العناية.").Finalize(P(15, 35)).Pay(P(15, 40), 4000m, "InstaPay");
        new VisitScript(plan, w, 410, "gp3", "demo") // a root canal with part left to pay: the rest is collected today (a payment-only row)
            .Book(P(8, 40), P(11, 0), 45, "علاج عصب").Confirm(P(8, 45)).Arrive(P(10, 55)).Start(P(11, 2))
            .Notes(P(11, 5), "ألم مع الساخن والبارد؛ بدء علاج العصب.", "150.00")
            .Treat(P(11, 15), "RootCanal", "2200.00", ["36"]).Finalize(P(11, 50)).Pay(P(11, 55), 1000m);
        new VisitScript(plan, w, 416, "gp6", "two").Book(P(8, 50), P(12, 30), 30, "كشف").Confirm(P(8, 55)).SetStatus(P(13, 15), "NoShow");

        // Leads of the previous day: an overdue follow-up and one due today.
        plan.At(P(10, 0), "lead overdue follow-up", async () =>
        {
            var lead = await w.Moderator.PostAsync("/api/moderator/leads", new { name = (string?)null, phone = d.Phone(51), salesEmployeeId = w.SalesStaff("demo").StaffId });
            var sales = w.SalesSession("demo");
            await sales.PutAsync($"/api/sales/leads/{lead.Id()}/name", new { name = "سلمى رأفت شعبان" }, (await sales.GetAsync($"/api/sales/leads/{lead.Id()}")).Ver());
            await sales.PostAsync($"/api/sales/leads/{lead.Id()}/contacts",
                new { outcome = "NoAnswer", notes = "لم ترد — كان يجب معاودة الاتصال في نفس اليوم", nextFollowUpDate = Day(d.Prev) });
            w.Bump("today: leads with an overdue follow-up");
        });
        plan.At(P(11, 0), "lead due today", async () =>
        {
            var lead = await w.Moderator.PostAsync("/api/moderator/leads", new { name = (string?)null, phone = d.Phone(52), salesEmployeeId = w.SalesStaff("demo").StaffId });
            var sales = w.SalesSession("demo");
            await sales.PutAsync($"/api/sales/leads/{lead.Id()}/name", new { name = "تامر سعد الدين" }, (await sales.GetAsync($"/api/sales/leads/{lead.Id()}")).Ver());
            await sales.PostAsync($"/api/sales/leads/{lead.Id()}/contacts",
                new { outcome = "Interested", notes = "مهتم بالزراعة — يسأل عن التقسيط", nextFollowUpDate = Day(d.Today) });
            w.Bump("today: leads due today");
        });

        // The previous day's bills (the Manager) and a refill (Reception).
        plan.At(P(16, 0), "previous day expenses", async () =>
        {
            await w.Manager.PostAsync("/api/manager/expenses", new
            {
                expenseDate = Day(d.Prev), categoryId = w.ExpenseCategories["مياه"], description = "فاتورة المياه", amount = "420.00", paymentMethodCode = "Cash",
                paidToVendor = "شركة المياه", notes = (string?)null,
            });
            await w.Manager.PostAsync("/api/manager/expenses", new
            {
                expenseDate = Day(d.Prev), categoryId = w.ExpenseCategories["كهرباء"], description = "فاتورة الكهرباء", amount = "1350.00", paymentMethodCode = "InstaPay",
                paidToVendor = "شركة الكهرباء", notes = (string?)null,
            });
            await w.SalesSession("two").PostKeyedAsync("/api/sales/expenses",
                new { categoryId = w.ExpenseCategories["غاز"], amount = "260.00", specification = "تعبئة أسطوانة غاز", notes = (string?)null });
            w.Bump("today: expenses (previous day)", 3);
        });

        // ——— Today: Dr. Karim (doctor.demo) ———
        new VisitScript(plan, w, 401, "demo", "demo") // new patient with Medical History: consultation + filling, paid in full (cash)
            .Book(NextBooking(), T(9, 0), 30, "كشف وحشو").Confirm(NextConfirmation()).Arrive(T(8, 55)).Start(T(9, 2))
            .Notes(T(9, 5), "تسوس في ضرس علوي؛ حشو كومبوزيت.", "150.00")
            .Treat(T(9, 15), "Filling", "800.00", ["26"], Details("filling_type=Composite;composite_zone=Posterior"))
            .Finalize(T(9, 30)).PayAll(T(9, 35));
        new VisitScript(plan, w, 404, "demo", "demo") // root canal, part Cash + part InstaPay, still owes (ready for «تسجيل دفعة»)
            .Book(NextBooking(), T(9, 45), 45, "علاج عصب").Confirm(NextConfirmation()).Arrive(T(9, 40)).Start(T(9, 47))
            .Treat(T(9, 55), "RootCanal", "2000.00", ["46"])
            .Finalize(T(10, 20)).Pay(T(10, 25), 800m).Pay(T(10, 27), 400m, "InstaPay");
        new VisitScript(plan, w, 402, "demo", "demo") // a converted Lead: extraction, paid by Visa (commissionable after arrival)
            .Book(NextBooking(), T(10, 30), 30, "خلع").Confirm(NextConfirmation()).Arrive(T(10, 28)).Start(T(10, 32))
            .Treat(T(10, 40), "Extraction", "700.00", ["38"], Details("extraction_type=Simple"))
            .Finalize(T(10, 55)).PayAll(T(11, 0), "Visa");
        new VisitScript(plan, w, 405, "demo", "two").Book(NextBooking(), T(11, 15), 30, "كشف").Confirm(NextConfirmation())
            .SetStatus(T(8, 30), "Cancelled", "اعتذرت المريضة هاتفياً");
        new VisitScript(plan, w, 407, "demo", "two").Book(NextBooking(), T(12, 0), 30, "كشف").Confirm(NextConfirmation()).SetStatus(T(12, 45), "NoShow");
        new VisitScript(plan, w, 406, "demo", "demo") // arrived and waiting — the Doctor can start the Visit
            .Book(NextBooking(), T(13, 30), 30, "كشف وتنظيف").Confirm(NextConfirmation()).Arrive(T(13, 25));
        new VisitScript(plan, w, 412, "demo", "two").Book(NextBooking(), T(17, 0), 30, "حشو").Confirm(NextConfirmation()); // waiting for Reception's arrival
        new VisitScript(plan, w, 417, "demo", "demo").Book(NextBooking(), T(18, 0), 30, "كشف"); // booked, not confirmed — ready to confirm / reschedule

        // ——— Today: Dr. Sara — prosthetics with their lab expenses ———
        new VisitScript(plan, w, 411, "gp2", "demo") // porcelain crown: «مصاريف معمل» 900; paid in full by InstaPay
            .Book(NextBooking(), T(9, 30), 60, "تاج بورسلين").Confirm(NextConfirmation()).Arrive(T(9, 25)).Start(T(9, 32))
            .Notes(T(9, 35), "تحضير السن الأمامي لتاج بورسلين وأخذ الطبعة.")
            .Treat(T(9, 45), "FixedProsthetics", "3200.00", ["21"], new { material = "PorcelainPFM" })
            .FixedLab(T(9, 50), "900.00").Finalize(T(10, 25)).PayAll(T(10, 30), "InstaPay");
        new VisitScript(plan, w, 414, "gp2", "two") // partial flexible denture: «مصاريف معمل» 1,250; a 4-month plan; first part Cash + Visa
            .Book(NextBooking(), T(10, 45), 60, "طقم جزئي مرن").Confirm(NextConfirmation()).Arrive(T(10, 40)).Start(T(10, 47))
            .Treat(T(11, 0), "RemovableProsthetics", "3600.00", ["34", "35", "36", "44", "45", "46"], new { type = "Partial", material = "FlexibleAcrylic" })
            .FixedLab(T(11, 5), "1250.00").InstallmentMonths(T(11, 8), 4)
            .Finalize(T(11, 40)).Pay(T(11, 45), 600m).Pay(T(11, 47), 300m, "Visa");
        new VisitScript(plan, w, 415, "gp2", "demo") // In Treatment: a filling added and priced, not finalized yet
            .Book(NextBooking(), T(13, 0), 30, "حشو").Confirm(NextConfirmation()).Arrive(T(12, 55)).Start(T(13, 2))
            .Treat(T(13, 15), "Filling", "700.00", ["15"], Details("filling_type=GIC"));
        new VisitScript(plan, w, 419, "gp2", "demo").Book(NextBooking(), T(16, 30), 45, "تركيب تاج").Confirm(NextConfirmation());

        // ——— Today: Dr. Ahmed — two implants with the three expense parts, a rescheduled appointment ———
        new VisitScript(plan, w, 420, "gp3", "two") // implant: Crown 3,200 + Abutment 450 + Screw 950; part paid in cash, the rest owed
            .Book(NextBooking(), T(9, 0), 60, "زراعة").Confirm(NextConfirmation()).Arrive(T(8, 55)).Start(T(9, 3))
            .Notes(T(9, 5), "زراعة ضرس سفلي؛ العظم كافٍ.")
            .Treat(T(9, 15), "Implant", "12000.00", ["46"])
            .Implant(T(9, 25), boneGraft: false, membrane: false, procedureDate: Day(d.Today), healingMonths: 3)
            .ImplantCosts(T(9, 30), "3200.00", "450.00", "950.00")
            .Finalize(T(10, 0)).Pay(T(10, 5), 4000m);
        new VisitScript(plan, w, 426, "gp3", "two") // implant with bone graft: Crown 2,800 + Abutment 0 + Screw 850; paid in full by Visa
            .Book(NextBooking(), T(10, 30), 60, "زراعة").Confirm(NextConfirmation()).Arrive(T(10, 25)).Start(T(10, 32))
            .Treat(T(10, 45), "Implant", "11000.00", ["36"])
            .Implant(T(10, 55), boneGraft: true, membrane: true, procedureDate: Day(d.Today), healingMonths: 4)
            .ImplantCosts(T(11, 0), "2800.00", "0.00", "850.00")
            .Finalize(T(11, 25)).PayAll(T(11, 30), "Visa");
        new VisitScript(plan, w, 422, "gp3", "two").Book(NextBooking(), T(12, 30), 45, "خلع ضرس العقل") // moved to the next working day
            .Confirm(NextConfirmation()).Reschedule(T(10, 10), N(10, 0), 45, "طلب المريض تأجيل الموعد");
        new VisitScript(plan, w, 424, "gp3", "two").Book(NextBooking(), T(17, 30), 30, "كشف").Confirm(NextConfirmation()); // a Lead, still to come

        // ——— Today: Dr. Yasmin — cleaning, two procedures + a refund, a reversed payment, a waiting patient ———
        new VisitScript(plan, w, 421, "gp4", "demo")
            .Book(NextBooking(), T(9, 15), 30, "تنظيف").Confirm(NextConfirmation()).Arrive(T(9, 10)).Start(T(9, 17))
            .Notes(T(9, 20), "جير متوسط؛ تنظيف وتلميع.", "150.00").Treat(T(9, 25), "ScalingCleaning", "450.00")
            .Finalize(T(9, 45)).PayAll(T(9, 50));
        new VisitScript(plan, w, 418, "gp4", "two") // a Lead: root canal + filling in one Visit, paid in cash, part refunded by the Manager
            .Book(NextBooking(), T(10, 0), 60, "علاج عصب وحشو").Confirm(NextConfirmation()).Arrive(T(9, 58)).Start(T(10, 3))
            .Treat(T(10, 10), "RootCanal", "2000.00", ["16"]).Treat(T(10, 35), "Filling", "600.00", ["15"], Details("filling_type=Composite;composite_zone=Posterior"))
            .Finalize(T(11, 0));
        PayAndCorrect(plan, w, 418, "two", T(11, 5), 2000m, "Cash", refund: 300m, at: T(12, 30));
        new VisitScript(plan, w, 423, "gp4", "demo") // a filling: InstaPay entered by mistake is reversed, then paid in cash
            .Book(NextBooking(), T(11, 30), 30, "حشو").Confirm(NextConfirmation()).Arrive(T(11, 25)).Start(T(11, 32))
            .Treat(T(11, 40), "Filling", "800.00", ["24"], Details("filling_type=Composite;composite_zone=Anterior")).Finalize(T(12, 0));
        PayAndCorrect(plan, w, 423, "demo", T(12, 5), 800m, "InstaPay", refund: null, at: T(12, 15));
        PayOutstanding(plan, w, 423, "demo", T(12, 20), 800m, "Cash", "payment after the reversal", requires: World.PaymentKey(423));
        new VisitScript(plan, w, 425, "gp4", "demo").Book(NextBooking(), T(13, 15), 30, "كشف").Confirm(NextConfirmation()).Arrive(T(13, 10)); // waiting

        // ——— Today: Dr. Nourhan — consultation only, an unpaid extraction, a direct walk-in, an afternoon booking ———
        new VisitScript(plan, w, 202, "gp6", "two") // returning patient (her Medical History updated this morning)
            .Book(NextBooking(), T(9, 30), 30, "كشف دوري").Confirm(NextConfirmation()).Arrive(T(9, 25)).Start(T(9, 32))
            .Notes(T(9, 35), "فحص دوري؛ لا يحتاج علاجاً الآن.", "150.00").Finalize(T(9, 50)).PayAll(T(9, 55), "InstaPay");
        new VisitScript(plan, w, 413, "gp6", "demo") // a Lead: surgical extraction, nothing paid yet (ready for «تسجيل دفعة»)
            .Book(NextBooking(), T(10, 15), 45, "خلع جراحي").Confirm(NextConfirmation()).Arrive(T(10, 10)).Start(T(10, 17))
            .Treat(T(10, 30), "Extraction", "1100.00", ["48"], Details("extraction_type=Surgical")).Finalize(T(11, 0));
        new VisitScript(plan, w, 427, "gp6", "demo") // a direct walk-in: a Visit without any appointment, paid in cash
            .Start(T(12, 0), fromAppointment: false)
            .Treat(T(12, 10), "Extraction", "650.00", ["28"], Details("extraction_type=Simple")).Finalize(T(12, 25)).PayAll(T(12, 30));
        new VisitScript(plan, w, 428, "gp6", "two").Book(NextBooking(), T(16, 0), 30, "كشف"); // booked, not confirmed

        // ——— Today: Dr. Mona (afternoon) — an orthodontic follow-up and a consultation still to come ———
        new VisitScript(plan, w, 409, "ortho", "two").Book(T(11, 20), T(15, 0), 30, "متابعة تقويم").Confirm(T(11, 21));
        new VisitScript(plan, w, 101, "ortho", "demo").Book(T(11, 25), T(16, 30), 45, "استشارة تقويم");

        // ——— Payment-only rows of today: an earlier balance, a prosthetic installment, an orthodontic installment ———
        PayOldDebt(plan, w, 410, "demo", T(11, 10), null, "Cash", "earlier balance");
        PayOldDebt(plan, w, 403, "two", T(11, 20), 1000m, "Cash", "prosthetic installment");
        w.ScenarioStep(plan, T(11, 30), "ortho installment 409", async () =>
        {
            var sales = w.SalesSession("two");
            var orthoCase = (await sales.GetAsync($"/api/sales/orthodontic-cases?patientId={w.Patients[409].Id}")).Items()
                .Single(c => c.GetProperty("chargeEstablished").GetBoolean());
            var first = orthoCase.GetProperty("installments").EnumerateArray()
                .Where(i => i.GetProperty("isActive").GetBoolean() && Dec(i, "remaining") > 0).OrderBy(i => i.GetProperty("number").GetInt32()).First();
            var amount = Math.Min(1000m, Dec(first, "remaining"));
            var payment = await sales.PostKeyedAsync("/api/sales/payments", new
            {
                patientId = w.Patients[409].Id, amount = Json.Money(amount), method = "InstaPay",
                allocations = new[] { new { chargeId = orthoCase.GuidOf("chargeId"), amount = Json.Money(amount) } },
            });
            var allocationId = payment.GetProperty("allocations").EnumerateArray().Single().GuidOf("allocationId");
            await sales.PostAsync($"/api/sales/orthodontic-cases/{orthoCase.GuidOf("treatmentCaseId")}/installment-payments",
                new { applications = new[] { new { allocationId, installmentId = first.Id(), amount = Json.Money(amount) } } });
            w.Bump("today: orthodontic installments paid");
            w.Bump("payments");
        }, [409]);

        // ——— Medical History completed later for a returning patient (create if missing, otherwise an If-Match update) ———
        plan.At(T(8, 40), "medical history update 202", async () =>
        {
            var sales = w.SalesSession("two");
            var url = $"/api/sales/patients/{w.Patients[202].Id}/medical-history";
            var answers = new
            {
                hasAllergy = false, hasHypertension = true, hasViralHepatitis = false, hasDiabetes = false, hasKidneyProblems = false,
                hasBleedingOrClottingProblem = false, hasHeartProblems = false, hasRheumaticDisease = false, isSmoker = false,
                hasPreviousSurgicalOperations = true, isTakingMedications = true, lastDentalVisit = "منذ ستة أشهر", isPregnant = (bool?)null,
                isBreastfeeding = (bool?)null,
            };
            string? etag;
            try
            {
                (_, etag) = await sales.GetVersionedAsync(url);
            }
            catch (SeedException e) when (e.Message.Contains("-> 404", StringComparison.Ordinal))
            {
                etag = null; // no intake yet: the first PUT creates it
            }

            await sales.PutVersionedAsync(url, answers, etag);

            w.Bump("today: medical history updated later");
        }, [World.PatientKey(202)]);

        // ——— Today's Leads (registered by the Moderator): untouched phone-only Leads, worked ones, one booked for the next day ———
        var leadAt = T(9, 0);
        foreach (var (n, sales, name, outcome, followUp, note) in new (int, string, string?, string?, string?, string?)[]
        {
            (53, "demo", null, null, null, null),
            (54, "demo", null, null, null, null),
            (55, "two", null, null, null, null),
            (56, "demo", "أسماء حامد قرني", "NoAnswer", Day(d.Today), "لم ترد صباحاً — معاودة الاتصال مساءً"),
            (57, "demo", "شريف عاطف الدالي", "Interested", Day(d.Next), "يسأل عن تبييض الأسنان"),
            (58, "two", "منى فتحي أبو زيد", "WhatsAppSent", Day(d.Next), "أُرسلت الأسعار على واتساب"),
            (59, "two", "حمدي رجب السعدني", "NotInterested", null, "لا يرغب حالياً"),
        })
        {
            plan.At(leadAt = leadAt.AddMinutes(7), $"lead {d.Phone(n)}", async () =>
            {
                var created = await w.Moderator.PostAsync("/api/moderator/leads", new { name = (string?)null, phone = d.Phone(n), salesEmployeeId = w.SalesStaff(sales).StaffId });
                w.Facts[$"lead:{d.Phone(n)}"] = created.Id();
                w.Bump("today: leads registered by the Moderator");
            });
            if (name is null)
            {
                continue;
            }

            plan.At(leadAt.AddMinutes(40), $"work lead {d.Phone(n)}", async () =>
            {
                var session = w.SalesSession(sales);
                var id = w.Facts[$"lead:{d.Phone(n)}"];
                await session.PutAsync($"/api/sales/leads/{id}/name", new { name }, (await session.GetAsync($"/api/sales/leads/{id}")).Ver());
                await session.PostAsync($"/api/sales/leads/{id}/contacts", new { outcome, notes = note, nextFollowUpDate = followUp });
                w.Bump("today: leads contacted");
            });
        }

        // A Lead converted today and booked for the next working day («مهتم وحجز»).
        new VisitScript(plan, w, 408, "demo", "demo").Book(T(12, 40), N(11, 0), 30, "كشف").Confirm(T(12, 41));
        plan.At(T(12, 42), "lead 408 interested and booked", async () =>
        {
            await w.SalesSession("demo").PostAsync($"/api/sales/leads/{w.Facts["lead:408"]}/contacts",
                new { outcome = "InterestedBooked", notes = "تم الحجز مع د. كريم", nextFollowUpDate = (string?)null });
            w.Bump("today: leads booked");
        }, [World.PatientKey(408)]);

        // ——— The next working day: bookings across the Doctors ———
        new VisitScript(plan, w, 403, "gp2", "two").Book(T(13, 0), N(10, 0), 30, "تجربة الطقم").Confirm(T(13, 1));
        new VisitScript(plan, w, 404, "demo", "demo").Book(T(13, 3), N(9, 30), 45, "استكمال علاج العصب").Confirm(T(13, 4));
        new VisitScript(plan, w, 420, "gp3", "two").Book(T(13, 6), N(12, 0), 20, "متابعة بعد الزراعة");
        new VisitScript(plan, w, 413, "gp6", "demo").Book(T(13, 9), N(16, 30), 20, "فك الغرز").Confirm(T(13, 10));

        // ——— Today's operating expenses (Reception from the Daily Sheet, the Manager from «المصروفات») ———
        plan.At(T(12, 50), "today expenses", async () =>
        {
            var demo = w.SalesSession("demo");
            await demo.PostKeyedAsync("/api/sales/expenses",
                new { categoryId = w.ExpenseCategories["مستلزمات طبية"], amount = "780.00", specification = "قطن وشاش وخيوط جراحية", notes = (string?)null });
            await demo.PostKeyedAsync("/api/sales/expenses",
                new { categoryId = w.ExpenseCategories["مواد تعقيم ومكافحة العدوى"], amount = "340.00", specification = "أكياس تعقيم ومحلول تطهير", notes = (string?)null });
            await w.SalesSession("two").PostKeyedAsync("/api/sales/expenses",
                new { categoryId = w.ExpenseCategories["نظافة"], amount = "150.00", specification = "أدوات ومنظفات", notes = "شراء من السوبر ماركت" });
            await w.Manager.PostAsync("/api/manager/expenses", new
            {
                expenseDate = Day(d.Today), categoryId = w.ExpenseCategories["صيانة وإصلاح"], description = "صيانة ضاغط كرسي الأسنان رقم 2", amount = "650.00",
                paymentMethodCode = "Cash", paidToVendor = "فني الصيانة", notes = (string?)null,
            });
            w.Bump("today: expenses (today)", 4);
        });

        // ——— The sentinel becomes «مكتملة»: a later run on this date does nothing ———
        plan.At(T(13, 40), "today complete", async () =>
        {
            var sales = w.SalesSession("demo");
            var id = w.Patients[401].Id;
            var view = await sales.GetAsync($"/api/sales/patients/{id}");
            await sales.PutAsync($"/api/sales/patients/{id}/contact", new
            {
                phone = d.SentinelPhone, whatsapp = d.SentinelPhone, email = (string?)null, address = "القاهرة", crmNotes = d.Complete,
            }, view.Str("contactVersion"));
        }, [World.PatientKey(401)]);
    }

    /// <summary>
    /// The pack's second phase (Owner decision 2026-11-21, «مصاريف المعمل» / «مصاريف الزراعة» complete): Implants with the three expense
    /// parts (Crown / Abutment / Screw since Owner decision 2026-11-27) by two more Doctors (د. هشام, د. ياسمين), so the implant sheet has broken-down cases of three Doctors on the pack day besides
    /// د. أحمد's, and its Doctor filter shows real differences. The lab sheet already has Fixed + Removable of several Doctors (the main
    /// history and the first phase). Real visits through the API; run once per pack date (sentinel note).
    /// </summary>
    private static void RegisterTodaySheets(Plan plan, World w, TodayPack d)
    {
        DateTimeOffset P(int h, int m = 0) => w.Time.At(d.Prev, h, m);
        DateTimeOffset T(int h, int m = 0) => w.Time.At(d.Today, h, m);

        plan.At(P(7, 28), "find the pack sentinel", async () =>
        {
            var found = await w.SalesSession("demo").PostAsync("/api/sales/patients/search", new { query = d.SentinelPhone, page = 1, pageSize = 5 });
            var sentinel = found.Items().FirstOrDefault(p => p.Str("fullName") == TodayPeople[0].Name);
            if (sentinel.ValueKind != JsonValueKind.Object)
            {
                throw new SeedException($"The pack sentinel {d.SentinelPhone} was not found.");
            }

            w.Patients[401] = new PatientRef(sentinel.Id(), sentinel.Str("patientCode"), TodayPeople[0].Name, 401);
        }, provides: [World.PatientKey(401)]);
        plan.At(P(7, 29), "sheets in progress", () => SetTodayNoteAsync(w, d, d.SheetsInProgress), [World.PatientKey(401)]);
        RegisterTodayPerson(plan, w, d, (429, "هالة مجدي الشناوي", 1980, "demo", "reception"), P(7, 40));
        RegisterTodayPerson(plan, w, d, (430, "رامي نبيل عزمي", 1975, "two", "reception"), P(7, 42));

        new VisitScript(plan, w, 429, "surgeon", "demo") // Dr. Hisham: implant Crown 3,500 + Abutment 600 + Screw 1,000; part paid in cash
            .Book(P(18, 30), T(11, 0), 60, "زراعة").Confirm(P(19, 30)).Arrive(T(10, 55)).Start(T(11, 2))
            .Notes(T(11, 5), "زراعة ضرس علوي؛ العظم كافٍ.")
            .Treat(T(11, 15), "Implant", "13000.00", ["16"])
            .Implant(T(11, 25), boneGraft: false, membrane: false, procedureDate: Day(d.Today), healingMonths: 3)
            .ImplantCosts(T(11, 30), "3500.00", "600.00", "1000.00")
            .Finalize(T(11, 55)).Pay(T(12, 0), 5000m);
        new VisitScript(plan, w, 430, "gp4", "two") // Dr. Yasmin: implant with bone graft, Crown 2,600 + Abutment 350 + Screw 800; Visa
            .Book(P(18, 32), T(12, 30), 60, "زراعة").Confirm(P(19, 31)).Arrive(T(12, 25)).Start(T(12, 32))
            .Treat(T(12, 40), "Implant", "10000.00", ["25"])
            .Implant(T(12, 50), boneGraft: true, membrane: false, procedureDate: Day(d.Today), healingMonths: 4)
            .ImplantCosts(T(12, 55), "2600.00", "350.00", "800.00")
            .Finalize(T(13, 15)).PayAll(T(13, 20), "Visa");
        plan.At(T(13, 42), "sheets complete", () => SetTodayNoteAsync(w, d, d.CompleteWithSheets), [World.PatientKey(401)]);
    }

    private static async Task SetTodayNoteAsync(World w, TodayPack d, string note)
    {
        var sales = w.SalesSession("demo");
        var id = w.Patients[401].Id;
        var view = await sales.GetAsync($"/api/sales/patients/{id}");
        await sales.PutAsync($"/api/sales/patients/{id}/contact", new
        {
            phone = d.SentinelPhone, whatsapp = d.SentinelPhone, email = (string?)null, address = "القاهرة", crmNotes = note,
        }, view.Str("contactVersion"));
        w.Bump(note == d.CompleteWithSheets ? "today: implant sheet phase" : "today: implant sheet phase started");
    }

    /// <summary>
    /// A new person of the pack: by Reception (plain registration), by Reception WITH Medical History (the 2026-11-21 one-save form), by the
    /// Moderator (assigned to a Sales employee), or a Lead the Moderator registers and Sales converts.
    /// </summary>
    private static void RegisterTodayPerson(Plan plan, World w, TodayPack d, (int Index, string Name, int BirthYear, string Sales, string How) p, DateTimeOffset at)
    {
        var phone = p.Index == 401 ? d.SentinelPhone : d.Phone(p.Index - 400 + 1);
        var dateOfBirth = $"{p.BirthYear}-{1 + p.Index % 12:00}-{1 + p.Index * 7 % 27:00}";
        var notes = p.Index == 401 ? d.InProgress : Cast.Marker;
        object Patient() => new
        {
            fullName = p.Name, dateOfBirth, phone, whatsapp = p.Index % 2 == 0 ? phone : null, email = (string?)null, address = "القاهرة", crmNotes = notes,
        };

        if (p.How == "lead")
        {
            plan.At(at.AddMinutes(-60), $"lead for patient {p.Index}", async () =>
            {
                var lead = await w.Moderator.PostAsync("/api/moderator/leads", new { name = (string?)null, phone, salesEmployeeId = w.SalesStaff(p.Sales).StaffId });
                var sales = w.SalesSession(p.Sales);
                await sales.PutAsync($"/api/sales/leads/{lead.Id()}/name", new { name = p.Name }, (await sales.GetAsync($"/api/sales/leads/{lead.Id()}")).Ver());
                await sales.PostAsync($"/api/sales/leads/{lead.Id()}/contacts", new { outcome = "Interested", notes = "مهتم ويريد الحجز", nextFollowUpDate = (string?)null });
                w.Facts[$"lead:{p.Index}"] = lead.Id();
                w.Bump("today: leads converted to patients");
            });
            plan.At(at, $"convert lead {p.Index}", async () =>
            {
                var sales = w.SalesSession(p.Sales);
                var current = await sales.GetAsync($"/api/sales/leads/{w.Facts[$"lead:{p.Index}"]}");
                var converted = await sales.PostAsync($"/api/sales/leads/{current.Id()}/convert", Patient(), current.Ver());
                w.Patients[p.Index] = new PatientRef(converted.GuidOf("patientId"), converted.Str("patientCode"), p.Name, p.Index);
            }, provides: [World.PatientKey(p.Index)]);
            return;
        }

        plan.At(at, $"register patient {p.Index}", async () =>
        {
            JsonElement created;
            switch (p.How)
            {
                case "history":
                    created = await w.SalesSession(p.Sales).PostKeyedAsync("/api/sales/patients/with-medical-history", new
                    {
                        patient = Patient(),
                        medicalHistory = new
                        {
                            hasAllergy = p.Index % 3 == 0, hasHypertension = p.BirthYear < 1975, hasViralHepatitis = (bool?)null, hasDiabetes = p.BirthYear < 1970,
                            hasKidneyProblems = false, hasBleedingOrClottingProblem = (bool?)null, hasHeartProblems = false, hasRheumaticDisease = (bool?)null,
                            isSmoker = p.Index % 4 == 0, hasPreviousSurgicalOperations = (bool?)null, isTakingMedications = p.BirthYear < 1975,
                            lastDentalVisit = "منذ سنة تقريباً", isPregnant = (bool?)null, isBreastfeeding = (bool?)null,
                        },
                    });
                    w.Bump("today: patients registered with Medical History");
                    break;
                case "moderator":
                    created = await w.Moderator.PostAsync("/api/moderator/patients",
                        new { fullName = p.Name, dateOfBirth, phone, salesEmployeeId = w.SalesStaff(p.Sales).StaffId });
                    w.Bump("today: patients (by the Moderator, no Medical History)");
                    break;
                default:
                    created = await w.SalesSession(p.Sales).PostKeyedAsync("/api/sales/patients", Patient());
                    w.Bump("today: patients (by Reception, no Medical History)");
                    break;
            }

            var code = created.TryGetProperty("patientCode", out var c) ? c.GetString() ?? string.Empty : string.Empty;
            w.Patients[p.Index] = new PatientRef(created.Id(), code, p.Name, p.Index);
        }, provides: [World.PatientKey(p.Index)]);
    }

    private static string Day(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
