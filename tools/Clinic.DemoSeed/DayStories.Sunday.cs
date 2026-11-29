using System.Text.Json;

namespace Clinic.DemoSeed;

/// <summary>
/// Owner decision 2026-11-15 — Sunday 15 November 2026, "today" for hands-on testing: all seven active Doctors, ~30 appointments in every
/// status, the Daily Sheet's procedures and payment kinds, Leads at every stage, and patients left mid-way (waiting for Reception,
/// waiting for the Doctor, in a Visit, owing money) for the Owner to carry on by hand. Everything happens up to 16:55 Cairo, so the
/// phase runs only after that time (no record is ever dated in the future); the evening appointments stay open. Synthetic people only
/// (phones 0109915xxxx). Idempotent through its own sentinel patient.
/// </summary>
internal static partial class DayStories
{
    private static readonly DateOnly D15 = new(2026, 11, 15), D17 = new(2026, 11, 17);
    private const string SundaySentinelPhone = "01099150001";
    private const int SundaySentinelIndex = 301;
    private const string SundayInProgressNote = "بيانات تجريبية — يوم الأحد 15 نوفمبر (قيد التجهيز)";
    private const string SundayCompleteNote = "بيانات تجريبية — يوم الأحد 15 نوفمبر (مكتملة)";

    // Owner decision 2026-11-15 (Daily Sheet payments): a third step on top of a finished Sunday, with its own state on the same sentinel.
    private const string SundayPaymentsInProgressNote = "بيانات تجريبية — يوم الأحد 15 نوفمبر (دفعات الأقساط قيد التجهيز)";
    private const string SundayPaymentsCompleteNote = "بيانات تجريبية — يوم الأحد 15 نوفمبر (مكتملة مع دفعات الأقساط)";

    /// <summary>
    /// Sunday's installment payments (after the scripted day, 16:56–16:58): the patient who settled her overdue first installment at her
    /// 14:00 follow-up also transfers part of the next one by InstaPay — recorded exactly as «تسجيل دفعة» on the Daily Sheet does it: one
    /// payment allocated to her existing Orthodontic charge, then applied to the installment she chose. No new case, no new plan.
    /// </summary>
    private static void RegisterSundayPayments(Plan plan, World w)
    {
        DateTimeOffset T(int h, int m) => w.Time.At(D15, h, m);
        foreach (var (index, query, name) in new[] { (SundaySentinelIndex, SundaySentinelPhone, "هبة الله سامح يوسف"), (207, "شيماء إيهاب سعيد", "شيماء إيهاب سعيد") })
        {
            plan.At(T(16, 55), $"find patient {index}", async () =>
            {
                var found = await w.SalesSession("demo").PostAsync("/api/sales/patients/search", new { query, page = 1, pageSize = 10 });
                var match = found.Items().FirstOrDefault(p => p.Str("fullName") == name);
                if (match.ValueKind != JsonValueKind.Object)
                {
                    throw new SeedException($"Demo patient «{name}» was not found.");
                }

                w.Patients[index] = new PatientRef(match.Id(), match.Str("patientCode"), name, index);
            }, provides: [World.PatientKey(index)]);
        }

        plan.At(T(16, 56), "Sunday payments in progress", () => SetSundayNoteAsync(w, SundayPaymentsInProgressNote), [World.PatientKey(SundaySentinelIndex)]);
        w.ScenarioStep(plan, T(16, 57), "ortho partial installment 207", async () =>
        {
            var sales = w.SalesSession("demo");
            var patientId = w.Patients[207].Id;
            var cases = (await sales.GetAsync($"/api/sales/orthodontic-cases?patientId={patientId}")).Items().Where(c => c.GetProperty("chargeEstablished").GetBoolean()).ToList();
            if (cases.Count != 1)
            {
                throw new SeedException($"Expected one Orthodontic case for «{w.Patients[207].Name}», found {cases.Count}.");
            }

            var next = cases[0].GetProperty("installments").EnumerateArray()
                .Where(i => i.GetProperty("isActive").GetBoolean() && Dec(i, "remaining") > 0).OrderBy(i => i.GetProperty("number").GetInt32()).First();
            var amount = Math.Min(750m, Dec(next, "remaining"));
            var payment = await sales.PostKeyedAsync("/api/sales/payments", new
            {
                patientId, amount = Json.Money(amount), method = "InstaPay",
                allocations = new[] { new { chargeId = cases[0].GuidOf("chargeId"), amount = Json.Money(amount) } },
            });
            var allocationId = payment.GetProperty("allocations").EnumerateArray().Single().GuidOf("allocationId");
            await sales.PostAsync($"/api/sales/orthodontic-cases/{cases[0].GuidOf("treatmentCaseId")}/installment-payments",
                new { applications = new[] { new { allocationId, installmentId = next.Id(), amount = Json.Money(amount) } } });
            w.Bump("days: orthodontic installments partly paid");
            w.Bump("payments");
        }, [207]);
        plan.At(T(16, 58), "Sunday payments complete", () => SetSundayNoteAsync(w, SundayPaymentsCompleteNote), [World.PatientKey(SundaySentinelIndex)]);
    }

    private static async Task SetSundayNoteAsync(World w, string note)
    {
        var sales = w.SalesSession("demo");
        var id = w.Patients[SundaySentinelIndex].Id;
        var view = await sales.GetAsync($"/api/sales/patients/{id}");
        await sales.PutAsync($"/api/sales/patients/{id}/contact", new
        {
            phone = SundaySentinelPhone, whatsapp = (string?)null, email = (string?)null, address = "القاهرة", crmNotes = note,
        }, view.Str("contactVersion"));
    }

    /// <summary>Every active demo Doctor works Sunday (standing hours, or the published weeks of 12 and 13 November).</summary>
    private static readonly string[] SundayDoctors = ["demo", "surgeon", "ortho", "gp2", "gp3", "gp4", "gp6"];

    /// <summary>New synthetic patients of Sunday. Several share «محمد» so a name search returns more than one match.</summary>
    private static readonly Person[] SundayPeople =
    [
        new(SundaySentinelIndex, "هبة الله سامح يوسف", 1992, SundaySentinelPhone, "demo", Origin.Reception),
        new(302, "محمد حسين الفقي", 1986, "01099150002", "demo", Origin.Lead),
        new(303, "أحمد سعيد البنا", 1994, "01099150003", "two", Origin.Lead),
        new(304, "نهى عادل رشوان", 1990, "01099150004", "demo", Origin.Lead),
        new(305, "كمال محمد الشناوي", 1971, "01099150005", "two", Origin.Moderator),
        new(306, "ياسمين محمد عبد السلام", 2001, "01099150006", "demo", Origin.Lead),
        new(307, "طارق فوزي المنياوي", 1968, "01099150007", "demo", Origin.Reception),
        new(308, "سامية إبراهيم الدسوقي", 1963, "01099150008", "two", Origin.Moderator),
        new(309, "محمود عاطف سرور", 1980, "01099150009", "demo", Origin.Reception),
        new(311, "رامي نشأت حبيب", 1988, "01099150011", "two", Origin.Reception),
        new(312, "عبد الرحمن محمد خليل", 1996, "01099150012", "two", Origin.Lead),
        new(313, "جنى شريف الألفي", 2009, "01099150013", "demo", Origin.Moderator),
        new(314, "إيمان صلاح الدين", 1977, "01099150014", "two", Origin.Reception),
        new(315, "شادي مدحت العربي", 1983, "01099150015", "demo", Origin.Moderator),
        new(316, "علا محمد بركات", 1999, "01099150016", "two", Origin.Moderator),
        new(317, "زياد أحمد قنديل", 2006, "01099150017", "demo", Origin.Lead),
        new(318, "هشام فكري الجمال", 1975, "01099150018", "two", Origin.Lead),
        new(319, "منى جمال الحفناوي", 1989, "01099150019", "two", Origin.Reception),
        new(320, "باسم حمدي الشيخ", 1993, "01099150020", "demo", Origin.Lead),
        new(321, "نرمين عصام البحيري", 1987, "01099150021", "demo", Origin.Reception),
        new(322, "فؤاد عبد العزيز ندا", 1958, "01099150022", "two", Origin.Moderator),
        new(323, "سلوى رمضان القاضي", 1982, "01099150023", "two", Origin.Reception),
        new(324, "أشرف محمد غالي", 1970, "01099150024", "demo", Origin.Moderator),
        new(325, "لبنى حسام شاهين", 1995, "01099150025", "demo", Origin.Reception),
        new(326, "مروان طلعت سليمان", 1991, "01099150026", "demo", Origin.Lead),
        new(327, "عزة محمود الكومي", 1955, "01099150027", "two", Origin.Moderator),
        new(328, "حسن علي المهدي", 1979, "01099150028", "demo", Origin.Reception),
    ];

    /// <summary>Patients who come back on Sunday: four of the Friday pack (by phone) and three of the main demo history (by name).</summary>
    private static readonly (int Index, string Query, string Name)[] SundayReturning =
    [
        (101, "01099130001", "منة الله محمد رضا"), (106, "01099130006", "عادل حسن الشاذلي"), (109, "01099130009", "حنان فاروق عيد"),
        (113, "01099130013", "إبراهيم رشدي حلاوة"), (202, "فاطمة علي حسن", "فاطمة علي حسن"), (206, "رنا محمد عوض", "رنا محمد عوض"),
        (207, "شيماء إيهاب سعيد", "شيماء إيهاب سعيد"),
    ];

    /// <summary>Leads the Moderator registers on Sunday and that stay Leads — some untouched, some worked — for manual testing.</summary>
    private static readonly (string Phone, string Sales, string? Name, string? Outcome, string? FollowUp, string? Note)[] SundayLeads =
    [
        ("01099150041", "demo", null, null, null, null),
        ("01099150042", "demo", null, null, null, null),
        ("01099150043", "two", null, null, null, null),
        ("01099150044", "demo", "سارة عادل منير", "NoAnswer", "2026-11-15", "لم ترد — إعادة الاتصال مساءً"),
        ("01099150045", "demo", "كريم حسام الدين", "Interested", "2026-11-16", "يسأل عن تكلفة التقويم"),
        ("01099150046", "demo", "داليا مصطفى رزق", "WhatsAppSent", "2026-11-17", "أُرسلت الأسعار على واتساب"),
        ("01099150047", "two", "عمرو سامي الحداد", "NotInterested", null, "لا يرغب حالياً"),
    ];

    /// <summary>The Sunday phase refuses to run before its last scripted minute (16:55 Cairo): nothing may be dated in the future.</summary>
    private static void EnsureSundayIsPast(ClinicTime time)
    {
        if (DateTimeOffset.UtcNow < time.At(D15, 17, 0))
        {
            throw new SeedException("Sunday 15 November 2026 is scripted up to 16:55 (Cairo). Run 'days' after 17:00 that day so no record is dated in the future.");
        }
    }

    private static void RegisterSunday(Plan plan, World w)
    {
        DateTimeOffset T(DateOnly d, int h, int m = 0) => w.Time.At(d, h, m);
        var booked = T(D14, 12, 0);
        var confirmed = T(D14, 18, 0);
        DateTimeOffset NextBooking() => booked = booked.AddMinutes(2);
        DateTimeOffset NextConfirmation() => confirmed = confirmed.AddMinutes(2);

        // ——— Saturday 14: the sentinel first, then the people, the returning patients and the bookings for Sunday ———
        RegisterPerson(plan, w, SundayPeople[0], T(D14, 8, 0));
        var minute = 0;
        foreach (var person in SundayPeople.Skip(1).Where(p => p.Index != 325))
        {
            RegisterPerson(plan, w, person, T(D14, 10, 0).AddMinutes(minute += 3)); // Lead conversions start 90 minutes earlier, after the sentinel
        }

        RegisterPerson(plan, w, SundayPeople.Single(p => p.Index == 325), T(D15, 12, 5)); // walks in on Sunday without an appointment

        foreach (var (index, query, name) in SundayReturning)
        {
            plan.At(T(D14, 8, 10), $"find returning patient {index}", async () =>
            {
                var found = await w.SalesSession("demo").PostAsync("/api/sales/patients/search", new { query, page = 1, pageSize = 10 });
                var match = found.Items().FirstOrDefault(p => p.Str("fullName") == name);
                if (match.ValueKind != JsonValueKind.Object)
                {
                    throw new SeedException($"Returning demo patient «{name}» was not found; run the main 'seed' (and the days of 12–14 November) first.");
                }

                w.Patients[index] = new PatientRef(match.Id(), match.Str("patientCode"), name, index);
            }, provides: [World.PatientKey(index)]);
        }

        // ——— Dr. Karim (the demo Doctor account): finished work in the morning, the afternoon left for hands-on testing ———
        new VisitScript(plan, w, 301, "demo", "demo") // Reception walk-in (Direct): consultation + filling, paid in full in cash — no commission
            .Book(NextBooking(), T(D15, 9, 30), 30, "كشف وحشو").Confirm(NextConfirmation()).Arrive(T(D15, 9, 25)).Start(T(D15, 9, 32))
            .Notes(T(D15, 9, 35), "تسوس في الضرس العلوي؛ حشو كومبوزيت.", "150.00")
            .Treat(T(D15, 9, 45), "Filling", "800.00", ["16"], Details("filling_type=Composite;composite_zone=Posterior"))
            .Finalize(T(D15, 10, 0)).PayAll(T(D15, 10, 5));
        new VisitScript(plan, w, 302, "demo", "demo") // Lead-sourced, arrived and paid (Cash + Visa): commissionable
            .Book(NextBooking(), T(D15, 10, 15), 45, "علاج عصب").Confirm(NextConfirmation()).Arrive(T(D15, 10, 10)).Start(T(D15, 10, 17))
            .Notes(T(D15, 10, 20), "ألم مع الساخن والبارد؛ بدء علاج العصب.", "150.00")
            .Treat(T(D15, 10, 30), "RootCanal", "2000.00", ["46"])
            .Finalize(T(D15, 11, 0)).Pay(T(D15, 11, 5), 1000m).PayAll(T(D15, 11, 7), "Visa");
        new VisitScript(plan, w, 303, "demo", "two") // Lead converted and confirmed, never came (No Show) — no commission
            .Book(NextBooking(), T(D15, 11, 30), 30, "كشف").Confirm(NextConfirmation()).SetStatus(T(D15, 12, 15), "NoShow");
        new VisitScript(plan, w, 304, "demo", "demo") // Lead-sourced, with the Doctor now: a Visit started, no treatment yet
            .Book(NextBooking(), T(D15, 16, 0), 30, "كشف وتنظيف").Confirm(NextConfirmation()).Arrive(T(D15, 15, 55)).Start(T(D15, 16, 5));
        new VisitScript(plan, w, 109, "demo", "demo") // arrived and waiting for the Doctor; still owes Friday's extraction
            .Book(NextBooking(), T(D15, 16, 30), 30, "متابعة بعد الخلع").Confirm(NextConfirmation()).Arrive(T(D15, 16, 25));
        new VisitScript(plan, w, 305, "demo", "two").Book(NextBooking(), T(D15, 18, 0), 30, "حشو").Confirm(NextConfirmation()); // waiting for Reception's arrival
        new VisitScript(plan, w, 306, "demo", "demo") // Lead converted and confirmed; the evening visit decides the commission
            .Book(NextBooking(), T(D15, 18, 45), 30, "كشف").Confirm(NextConfirmation());
        plan.At(booked.AddMinutes(1), "lead 306 interested and booked", async () =>
        {
            await w.SalesSession("demo").PostAsync($"/api/sales/leads/{w.Facts["lead:306"]}/contacts",
                new { outcome = "InterestedBooked", notes = "تم الحجز مع د. كريم مساء الأحد", nextFollowUpDate = (string?)null });
            w.Bump("days: leads booked");
        }, [World.PatientKey(306)]);
        new VisitScript(plan, w, 307, "demo", "demo").Book(NextBooking(), T(D15, 19, 30), 30, "تنظيف"); // booked, not confirmed yet

        // ——— Dr. Hisham (surgery, 12–20) ———
        new VisitScript(plan, w, 308, "surgeon", "two") // implant with its lab cost; Cash + InstaPay, balance left
            .Book(NextBooking(), T(D15, 12, 0), 60, "زراعة").Confirm(NextConfirmation()).Arrive(T(D15, 11, 55)).Start(T(D15, 12, 3))
            .Notes(T(D15, 12, 5), "زراعة ضرس سفلي؛ العظم كافٍ.")
            .Treat(T(D15, 12, 15), "Implant", "9000.00", ["36"])
            .Implant(T(D15, 12, 25), boneGraft: false, membrane: false, procedureDate: "2026-11-15", healingMonths: 3)
            .FixedLab(T(D15, 12, 30), "2500.00")
            .Finalize(T(D15, 13, 0)).Pay(T(D15, 13, 5), 3000m).Pay(T(D15, 13, 7), 2000m, "InstaPay");
        new VisitScript(plan, w, 309, "surgeon", "demo") // surgical extraction + consultation, Visa only, paid in full
            .Book(NextBooking(), T(D15, 13, 30), 45, "خلع جراحي").Confirm(NextConfirmation()).Arrive(T(D15, 13, 25)).Start(T(D15, 13, 33))
            .Notes(T(D15, 13, 35), "ضرس عقل مدفون جزئياً؛ خلع جراحي.", "150.00")
            .Treat(T(D15, 13, 45), "Extraction", "900.00", ["38"], Details("extraction_type=Surgical"))
            .Finalize(T(D15, 14, 15)).PayAll(T(D15, 14, 20), "Visa");
        new VisitScript(plan, w, 311, "surgeon", "two").Book(NextBooking(), T(D15, 14, 30), 45, "خلع ضرس العقل") // moved to Tuesday 17
            .Reschedule(T(D15, 10, 30), T(D17, 13, 0), 45, "طلب المريض تأجيل الموعد");
        new VisitScript(plan, w, 312, "surgeon", "two").Book(NextBooking(), T(D15, 17, 0), 45, "خلع ضرس العقل").Confirm(NextConfirmation()); // Lead, still to come

        // ——— Dr. Mona (orthodontics, 14–21): a monthly follow-up, a new case, a consultation and an evening follow-up ———
        OrthoFollowUp(plan, w, 207, NextBooking(), T(D15, 14, 0), "Cash");
        var orthoStart = new VisitScript(plan, w, 317, "ortho", "demo") // Lead-sourced: a new orthodontic case, the deposit paid by InstaPay
            .Book(NextBooking(), T(D15, 14, 30), 45, "تركيب تقويم").Confirm(NextConfirmation()).Arrive(T(D15, 14, 27)).Start(T(D15, 14, 33));
        w.ScenarioStep(plan, T(D15, 14, 40), "ortho case 317", async () =>
        {
            await w.DoctorSession("ortho").PostAsync($"/api/doctor/visits/{orthoStart.Visit.Id()}/orthodontic-cases", new
            {
                areas = new[] { "UpperArch", "LowerArch" }, applianceType = (string?)null, grossTotalPrice = "24000.00", depositAmount = "4000.00",
                numberOfMonths = 10,
            });
            w.Bump("days: orthodontic cases started");
        }, [317]);
        orthoStart.Notes(T(D15, 14, 50), "تركيب تقويم ثابت للفكين وشرح تعليمات العناية.").Finalize(T(D15, 15, 5)).Pay(T(D15, 15, 10), 4000m, "InstaPay");
        new VisitScript(plan, w, 313, "ortho", "demo") // consultation only, InstaPay only
            .Book(NextBooking(), T(D15, 15, 30), 45, "استشارة تقويم").Confirm(NextConfirmation()).Arrive(T(D15, 15, 25)).Start(T(D15, 15, 35))
            .Notes(T(D15, 15, 40), "تقييم تقويم؛ صور أشعة قبل تحديد الخطة.", "200.00")
            .Finalize(T(D15, 15, 55)).PayAll(T(D15, 16, 0), "InstaPay");
        new VisitScript(plan, w, 206, "ortho", "demo").Book(NextBooking(), T(D15, 18, 0), 30, "متابعة تقويم").Confirm(NextConfirmation());

        // ——— Dr. Sara ———
        new VisitScript(plan, w, 314, "gp2", "two") // simple extraction, cash only
            .Book(NextBooking(), T(D15, 9, 0), 30, "خلع").Confirm(NextConfirmation()).Arrive(T(D15, 8, 55)).Start(T(D15, 9, 2))
            .Treat(T(D15, 9, 10), "Extraction", "700.00", ["18"], Details("extraction_type=Simple"))
            .Finalize(T(D15, 9, 30)).PayAll(T(D15, 9, 35));
        new VisitScript(plan, w, 315, "gp2", "demo") // zirconia crown with its lab cost and a 4-month plan; first part Cash + InstaPay
            .Book(NextBooking(), T(D15, 10, 0), 60, "تاج زيركون").Confirm(NextConfirmation()).Arrive(T(D15, 9, 55)).Start(T(D15, 10, 3))
            .Notes(T(D15, 10, 5), "تحضير السن الأمامي العلوي لتاج زيركون وأخذ الطبعة.")
            .Treat(T(D15, 10, 15), "FixedProsthetics", "5500.00", ["11"], new { material = "Zirconia" })
            .FixedLab(T(D15, 10, 20), "1600.00").InstallmentMonths(T(D15, 10, 25), 4)
            .Finalize(T(D15, 10, 55)).Pay(T(D15, 11, 0), 1500m).Pay(T(D15, 11, 2), 500m, "InstaPay");
        new VisitScript(plan, w, 316, "gp2", "two").Book(NextBooking(), T(D15, 12, 0), 30, "كشف").Confirm(NextConfirmation())
            .SetStatus(T(D15, 12, 45), "NoShow");

        // ——— Dr. Ahmed: a denture try-in paying its installment, a refunded root canal, a reversed payment, a Visit in treatment ———
        new VisitScript(plan, w, 113, "gp3", "demo")
            .Book(NextBooking(), T(D15, 9, 30), 30, "تجربة الطقم").Confirm(NextConfirmation()).Arrive(T(D15, 9, 27)).Start(T(D15, 9, 33))
            .Notes(T(D15, 9, 36), "تجربة الطقم الجزئي وضبط الإطباق.").Finalize(T(D15, 9, 55));
        PayOldDebt(plan, w, 113, "demo", T(D15, 10, 0), 875m, "Cash", "prosthetic installment");
        new VisitScript(plan, w, 318, "gp3", "two") // Lead-sourced root canal paid in cash, part refunded by the Manager (commission follows the refund)
            .Book(NextBooking(), T(D15, 10, 30), 45, "علاج عصب").Confirm(NextConfirmation()).Arrive(T(D15, 10, 25)).Start(T(D15, 10, 33))
            .Treat(T(D15, 10, 45), "RootCanal", "2200.00", ["26"])
            .Finalize(T(D15, 11, 20));
        PayAndCorrect(plan, w, 318, "two", T(D15, 11, 25), 2200m, "Cash", refund: 300m, at: T(D15, 13, 0));
        new VisitScript(plan, w, 319, "gp3", "two") // filling: an InstaPay payment entered by mistake is reversed, then paid in cash
            .Book(NextBooking(), T(D15, 12, 0), 30, "حشو").Confirm(NextConfirmation()).Arrive(T(D15, 11, 55)).Start(T(D15, 12, 3))
            .Treat(T(D15, 12, 10), "Filling", "800.00", ["24"], Details("filling_type=GIC"))
            .Finalize(T(D15, 12, 30));
        PayAndCorrect(plan, w, 319, "two", T(D15, 12, 35), 800m, "InstaPay", refund: null, at: T(D15, 12, 50));
        PayOutstanding(plan, w, 319, "two", T(D15, 12, 55), 800m, "Cash", "payment after the reversal", requires: World.PaymentKey(319));
        new VisitScript(plan, w, 320, "gp3", "demo") // Lead-sourced, In Treatment: a filling added and priced, not finalized
            .Book(NextBooking(), T(D15, 16, 0), 30, "حشو").Confirm(NextConfirmation()).Arrive(T(D15, 15, 55)).Start(T(D15, 16, 5))
            .Treat(T(D15, 16, 15), "Filling", "800.00", ["14"], Details("filling_type=Composite;composite_zone=Anterior"));

        // ——— Dr. Yasmin: cleaning, two procedures in one Visit (part paid), a cancellation, a waiting patient, a walk-in ———
        new VisitScript(plan, w, 321, "gp4", "demo")
            .Book(NextBooking(), T(D15, 9, 15), 30, "تنظيف").Confirm(NextConfirmation()).Arrive(T(D15, 9, 10)).Start(T(D15, 9, 17))
            .Notes(T(D15, 9, 20), "جير متوسط؛ تنظيف وتلميع.", "150.00")
            .Treat(T(D15, 9, 25), "ScalingCleaning", "450.00")
            .Finalize(T(D15, 9, 45)).PayAll(T(D15, 9, 50));
        new VisitScript(plan, w, 322, "gp4", "two")
            .Book(NextBooking(), T(D15, 10, 0), 60, "خلع وحشو").Confirm(NextConfirmation()).Arrive(T(D15, 9, 58)).Start(T(D15, 10, 4))
            .Treat(T(D15, 10, 10), "Extraction", "700.00", ["48"], Details("extraction_type=Simple"))
            .Treat(T(D15, 10, 30), "Filling", "800.00", ["46"], Details("filling_type=Composite;composite_zone=Posterior"))
            .Finalize(T(D15, 11, 0)).Pay(T(D15, 11, 5), 1000m).Pay(T(D15, 11, 7), 300m, "Visa");
        new VisitScript(plan, w, 323, "gp4", "two").Book(NextBooking(), T(D15, 11, 30), 30, "كشف").Confirm(NextConfirmation())
            .SetStatus(T(D15, 9, 30), "Cancelled", "اعتذرت المريضة بالتليفون");
        new VisitScript(plan, w, 324, "gp4", "demo") // arrived, waiting for the Doctor
            .Book(NextBooking(), T(D15, 16, 30), 30, "كشف").Confirm(NextConfirmation()).Arrive(T(D15, 16, 28));
        new VisitScript(plan, w, 325, "gp4", "demo") // a direct walk-in: a Visit without any appointment, paid in cash
            .Start(T(D15, 12, 40), fromAppointment: false)
            .Treat(T(D15, 12, 45), "Extraction", "700.00", ["28"], Details("extraction_type=Simple"))
            .Finalize(T(D15, 13, 5)).PayAll(T(D15, 13, 10));

        // ——— Dr. Nourhan: consultation only, an unpaid Lead-sourced extraction, a complete denture, an evening booking ———
        new VisitScript(plan, w, 202, "gp6", "two")
            .Book(NextBooking(), T(D15, 9, 0), 30, "كشف").Confirm(NextConfirmation()).Arrive(T(D15, 8, 55)).Start(T(D15, 9, 3))
            .Notes(T(D15, 9, 6), "فحص دوري؛ لا يحتاج علاجاً الآن.", "150.00")
            .Finalize(T(D15, 9, 20)).PayAll(T(D15, 9, 25), "InstaPay");
        new VisitScript(plan, w, 326, "gp6", "demo") // Lead-sourced, arrived and treated, nothing paid yet
            .Book(NextBooking(), T(D15, 10, 0), 45, "خلع جراحي").Confirm(NextConfirmation()).Arrive(T(D15, 9, 55)).Start(T(D15, 10, 3))
            .Treat(T(D15, 10, 15), "Extraction", "900.00", ["48"], Details("extraction_type=Surgical"))
            .Finalize(T(D15, 10, 45));
        new VisitScript(plan, w, 327, "gp6", "two") // complete upper denture with its lab cost, 4-month plan, first part in cash
            .Book(NextBooking(), T(D15, 11, 0), 60, "طقم كامل علوي").Confirm(NextConfirmation()).Arrive(T(D15, 10, 55)).Start(T(D15, 11, 3))
            .Notes(T(D15, 11, 6), "طقم كامل علوي — أخذ الطبعة واختيار اللون.")
            .Treat(T(D15, 11, 15), "RemovableProsthetics", "4000.00", ["11", "12", "13", "14", "15", "16", "17", "21", "22", "23", "24", "25", "26", "27"],
                new { type = "Complete", material = "StandardAcrylic" })
            .FixedLab(T(D15, 11, 20), "1400.00").InstallmentMonths(T(D15, 11, 25), 4)
            .Finalize(T(D15, 11, 50)).Pay(T(D15, 11, 55), 1000m);
        new VisitScript(plan, w, 328, "gp6", "demo").Book(NextBooking(), T(D15, 17, 0), 30, "حشو").Confirm(NextConfirmation());

        // ——— Older balances collected on Sunday (payment-only rows on the sheet) ———
        PayOldDebt(plan, w, 101, "demo", T(D15, 12, 20), null, "Cash", "old balance");
        PayOldDebt(plan, w, 106, "two", T(D15, 15, 40), 1500m, "InstaPay", "old balance part");

        // ——— Leads that stay Leads, for hands-on testing (registered by the Moderator, some worked by Sales) ———
        var leadAt = T(D15, 10, 0);
        foreach (var lead in SundayLeads)
        {
            plan.At(leadAt = leadAt.AddMinutes(4), $"lead {lead.Phone}", async () =>
            {
                var created = await w.Moderator.PostAsync("/api/moderator/leads", new { name = (string?)null, phone = lead.Phone, salesEmployeeId = w.SalesStaff(lead.Sales).StaffId });
                w.Facts[$"lead:{lead.Phone}"] = created.Id();
                w.Bump("days: leads registered by the Moderator");
            });
            if (lead.Name is null)
            {
                continue;
            }

            plan.At(leadAt.AddMinutes(60), $"work lead {lead.Phone}", async () =>
            {
                var sales = w.SalesSession(lead.Sales);
                var id = w.Facts[$"lead:{lead.Phone}"];
                await sales.PutAsync($"/api/sales/leads/{id}/name", new { name = lead.Name }, (await sales.GetAsync($"/api/sales/leads/{id}")).Ver());
                await sales.PostAsync($"/api/sales/leads/{id}/contacts", new { outcome = lead.Outcome, notes = lead.Note, nextFollowUpDate = lead.FollowUp });
                w.Bump("days: leads contacted");
            });
        }

        // ——— Sunday's expenses (Reception and the Manager) ———
        plan.At(T(D15, 11, 30), "Sunday expenses", async () =>
        {
            await w.SalesSession("demo").PostAsync("/api/sales/expenses",
                new { categoryId = w.ExpenseCategories["مواد تعقيم ومكافحة العدوى"], amount = "280.00", specification = "قفازات ومطهرات" });
            await w.SalesSession("two").PostAsync("/api/sales/expenses", new { categoryId = w.ExpenseCategories["أدوية"], amount = "150.00", specification = "بنج موضعي" });
            await w.Manager.PostAsync("/api/manager/expenses", new
            {
                expenseDate = "2026-11-15", categoryId = w.ExpenseCategories["مستلزمات طبية"], description = "مواد حشو كومبوزيت",
                amount = "950.00", paymentMethodCode = "Cash", paidToVendor = "شركة المستلزمات الطبية", notes = (string?)null,
            });
            w.Bump("days: expenses", 3);
        });

        // ——— The Sunday sentinel becomes «مكتملة»: a later run does nothing ———
        plan.At(T(D15, 16, 55), "Sunday complete", async () =>
        {
            var sales = w.SalesSession("demo");
            var id = w.Patients[SundaySentinelIndex].Id;
            var view = await sales.GetAsync($"/api/sales/patients/{id}");
            await sales.PutAsync($"/api/sales/patients/{id}/contact", new
            {
                phone = SundaySentinelPhone, whatsapp = (string?)null, email = (string?)null, address = "القاهرة", crmNotes = SundayCompleteNote,
            }, view.Str("contactVersion"));
        }, [World.PatientKey(SundaySentinelIndex)]);
    }

    /// <summary>
    /// A payment on the patient's open charges, oldest first: <paramref name="amount"/>, or — when null — everything still owed. Never more
    /// than is owed (an older balance, a prosthetic installment).
    /// </summary>
    private static void PayOldDebt(Plan plan, World w, int patient, string salesKey, DateTimeOffset at, decimal? amount, string method, string label)
    {
        w.ScenarioStep(plan, at, $"{label} {patient}", async () =>
        {
            var sales = w.SalesSession(salesKey);
            var balance = await sales.GetAsync($"/api/sales/patients/{w.Patients[patient].Id}/balance");
            var open = balance.GetProperty("charges").EnumerateArray().Where(c => Dec(c, "outstanding") > 0).ToList();
            var left = Math.Min(amount ?? decimal.MaxValue, open.Sum(c => Dec(c, "outstanding")));
            if (left <= 0)
            {
                throw new SeedException($"Patient {patient} owes nothing; the scripted {label} cannot be collected.");
            }

            var total = left;
            var allocations = new List<object>();
            foreach (var charge in open)
            {
                var take = Math.Min(left, Dec(charge, "outstanding"));
                if (take > 0)
                {
                    allocations.Add(new { chargeId = charge.Id(), amount = Json.Money(take) });
                    left -= take;
                }
            }

            await sales.PostKeyedAsync("/api/sales/payments", new { patientId = w.Patients[patient].Id, amount = Json.Money(total), method, allocations });
            w.Bump("payments");
            w.Bump($"days: {label}");
        }, [patient], provides: [World.PaymentKey(patient)]);
    }
}
