namespace Clinic.Modules.Prescriptions.Infrastructure;

public sealed record CatalogCategoryDto(string Code, string Label);

/// <summary>One strength of a product; <c>DisplayName</c> is exactly what a catalog item stores as its medication name.</summary>
public sealed record CatalogVariantDto(string Strength, string DisplayName);

/// <summary>
/// A product in one pharmaceutical form, with the defaults the builder preselects. <c>Local</c> = added by the clinic («مضاف محلياً»);
/// its code is <c>local:{id}</c> and it has no manufacturer or defaults.
/// </summary>
public sealed record CatalogProductDto(
    string Code, string Brand, string Generic, string Manufacturer, string Category, string Form, bool Pediatric, IReadOnlyList<CatalogVariantDto> Variants,
    string DefaultDose, string DefaultFrequency, string DefaultDuration, IReadOnlyList<string> SuggestedInstructions, bool Local = false);

/// <summary>
/// The selectable values of the builder: the amount per dose by form («الكمية»), frequencies, durations, all ready-made
/// instructions and the instructions that suit each form (oral, rinse, topical). They are choices only, never recommendations.
/// </summary>
public sealed record CatalogChoicesDto(
    IReadOnlyDictionary<string, IReadOnlyList<string>> DosesByForm, IReadOnlyList<string> Frequencies, IReadOnlyList<string> Durations,
    IReadOnlyList<string> Instructions, IReadOnlyDictionary<string, IReadOnlyList<string>> InstructionsByForm);

public sealed record PrescriptionCatalogDto(IReadOnlyList<CatalogCategoryDto> Categories, IReadOnlyList<CatalogProductDto> Products, CatalogChoicesDto Choices);

/// <summary>
/// The structured prescription catalog (Owner decision 2026-11-01): commonly prescribed dental medications on the Egyptian market,
/// grouped by use, each with its manufacturer, form and strengths. The builder is selection-based; a medicine that is not listed is
/// entered through the explicit custom fallback (no catalog code). It is a prescribing aid only: the Doctor remains responsible for
/// the choice and the dose. The catalog is reviewed code, not user data.
/// </summary>
public static class PrescriptionCatalog
{
    /// <summary>The category of children's medicines; a clinic-added medicine may be filed under it (built-in products use the flag).</summary>
    public const string PediatricCategory = "pediatric";

    public static class Forms
    {
        public const string Tablet = "Tablet";
        public const string Capsule = "Capsule";
        public const string Syrup = "Syrup";
        public const string Suspension = "Suspension";
        public const string Mouthwash = "Mouthwash";
        public const string Gel = "Gel";
        public const string Paste = "Paste";

        public static readonly IReadOnlyList<string> All = [Tablet, Capsule, Syrup, Suspension, Mouthwash, Gel, Paste];
    }

    private static readonly string[] AfterFood = ["بعد الأكل"];
    private static readonly string[] Antibiotic = ["بعد الأكل", "إكمال الجرعة كاملة حتى لو تحسّنت الأعراض"];
    private static readonly string[] Oral =
        ["بعد الأكل", "قبل الأكل", "مع الأكل", "قبل الأكل بنصف ساعة", "على معدة فارغة", "عند اللزوم", "إكمال الجرعة كاملة حتى لو تحسّنت الأعراض", "تجنّب الكحوليات أثناء العلاج"];
    private static readonly string[] Liquid = [.. Oral, "رجّ الزجاجة قبل الاستخدام", "الجرعة حسب وزن الطفل"];
    private static readonly string[] Topical = ["استعمال موضعي", "بعد الأكل", "عند اللزوم"];
    private static readonly string[] Rinse = ["مضمضة لمدة 30 ثانية دون بلع", "عدم الأكل أو الشرب لمدة 30 دقيقة بعدها"];

    public static readonly IReadOnlyList<CatalogCategoryDto> Categories =
    [
        new("analgesic", "مسكنات ومضادات التهاب"),
        new("antibiotic", "مضادات حيوية"),
        new("mouthwash", "غسول الفم والمطهرات"),
        new("topical", "جل ومراهم موضعية للفم"),
        new("antifungal", "مضادات الفطريات"),
        new("postop", "بعد الخلع والجراحة"),
    ];

    public static readonly IReadOnlyList<CatalogProductDto> Products =
    [
        Product("brufen-tab", "Brufen", "Ibuprofen", "Abbott", "analgesic", Forms.Tablet, false, ["400 mg", "600 mg"], "قرص واحد", "3 مرات يومياً", "3 أيام", AfterFood),
        Product("brufen-syrup", "Brufen", "Ibuprofen", "Abbott", "analgesic", Forms.Syrup, true, ["100 mg / 5 ml"], "5 مل", "3 مرات يومياً", "3 أيام",
            ["بعد الأكل", "الجرعة حسب وزن الطفل"]),
        Product("cataflam-tab", "Cataflam", "Diclofenac potassium", "Novartis", "analgesic", Forms.Tablet, false, ["50 mg"], "قرص واحد", "مرتين يومياً", "3 أيام", AfterFood),
        Product("panadol-tab", "Panadol", "Paracetamol", "Haleon (GSK)", "analgesic", Forms.Tablet, false, ["500 mg"], "قرص واحد", "كل 8 ساعات", "3 أيام", ["عند اللزوم"]),
        Product("panadol-syrup", "Panadol Children", "Paracetamol", "Haleon (GSK)", "analgesic", Forms.Syrup, true, ["120 mg / 5 ml"], "5 مل", "كل 8 ساعات", "3 أيام",
            ["عند اللزوم", "الجرعة حسب وزن الطفل"]),
        Product("ketolac-tab", "Ketolac", "Ketorolac", "Amriya", "analgesic", Forms.Tablet, false, ["10 mg"], "قرص واحد", "مرتين يومياً", "3 أيام", AfterFood),
        Product("augmentin-tab", "Augmentin", "Amoxicillin + Clavulanic acid", "GSK", "antibiotic", Forms.Tablet, false, ["625 mg", "1 g"], "قرص واحد", "كل 12 ساعة", "7 أيام", Antibiotic),
        Product("augmentin-susp", "Augmentin", "Amoxicillin + Clavulanic acid", "GSK", "antibiotic", Forms.Suspension, true, ["228 mg / 5 ml", "457 mg / 5 ml"], "5 مل",
            "كل 12 ساعة", "7 أيام", ["بعد الأكل", "رجّ الزجاجة قبل الاستخدام", "إكمال الجرعة كاملة حتى لو تحسّنت الأعراض"]),
        Product("hibiotic-tab", "Hibiotic", "Amoxicillin + Clavulanic acid", "Amoun", "antibiotic", Forms.Tablet, false, ["625 mg", "1 g"], "قرص واحد", "كل 12 ساعة", "7 أيام", Antibiotic),
        Product("amoxil-cap", "Amoxil", "Amoxicillin", "GSK", "antibiotic", Forms.Capsule, false, ["500 mg"], "كبسولة واحدة", "كل 8 ساعات", "7 أيام", Antibiotic),
        Product("flagyl-tab", "Flagyl", "Metronidazole", "Sanofi", "antibiotic", Forms.Tablet, false, ["500 mg"], "قرص واحد", "كل 8 ساعات", "7 أيام",
            ["بعد الأكل", "تجنّب الكحوليات أثناء العلاج"]),
        Product("dalacin-cap", "Dalacin C", "Clindamycin", "Pfizer", "antibiotic", Forms.Capsule, false, ["300 mg"], "كبسولة واحدة", "كل 8 ساعات", "7 أيام",
            ["مع كوب ماء كامل", "إكمال الجرعة كاملة حتى لو تحسّنت الأعراض"]),
        Product("zithromax-tab", "Zithromax", "Azithromycin", "Pfizer", "antibiotic", Forms.Tablet, false, ["500 mg"], "قرص واحد", "مرة يومياً", "3 أيام", ["قبل الأكل بساعة أو بعده بساعتين"]),
        Product("hexitol-mw", "Hexitol", "Chlorhexidine gluconate", "Arab Drug Company (ADCO)", "mouthwash", Forms.Mouthwash, false, ["0.125%"], "15 مل", "مرتين يومياً", "7 أيام", Rinse),
        Product("corsodyl-mw", "Corsodyl", "Chlorhexidine gluconate", "Haleon (GSK)", "mouthwash", Forms.Mouthwash, false, ["0.2%"], "10 مل", "مرتين يومياً", "7 أيام", Rinse),
        Product("listerine-mw", "Listerine Cool Mint", "Essential oils", "Kenvue", "mouthwash", Forms.Mouthwash, false, [""], "20 مل", "مرتين يومياً", "14 يوماً", Rinse),
        Product("daktarin-gel", "Daktarin Oral Gel", "Miconazole", "Janssen", "antifungal", Forms.Gel, true, ["2%"], "طبقة رقيقة على المنطقة المصابة", "4 مرات يومياً", "7 أيام",
            ["بعد الأكل", "يُترك في الفم أطول فترة ممكنة قبل البلع"]),
        Product("mycostatin-susp", "Mycostatin", "Nystatin", "Bristol-Myers Squibb", "antifungal", Forms.Suspension, true, ["100,000 IU / ml"], "1 مل", "4 مرات يومياً", "7 أيام",
            ["يُحتفظ به في الفم قبل البلع", "رجّ الزجاجة قبل الاستخدام"]),
        Product("kenalog-orabase", "Kenalog in Orabase", "Triamcinolone acetonide", "Bristol-Myers Squibb", "topical", Forms.Paste, false, ["0.1%"], "طبقة رقيقة على المنطقة المصابة",
            "3 مرات يومياً", "7 أيام", ["بعد الأكل وقبل النوم", "لا يُدلك على المنطقة"]),
        Product("bonjela-gel", "Bonjela", "Choline salicylate", "Reckitt", "topical", Forms.Gel, false, ["8.7%"], "طبقة رقيقة على المنطقة المصابة", "3 مرات يومياً", "5 أيام",
            ["لا يُستخدم لمن هم أقل من 16 سنة"]),
        Product("alphintern-tab", "Alphintern", "Chymotrypsin + Trypsin", "Amoun", "postop", Forms.Tablet, false, [""], "قرصان", "3 مرات يومياً", "5 أيام",
            ["قبل الأكل بنصف ساعة"]),
    ];

    public static readonly CatalogChoicesDto Choices = new(
        new Dictionary<string, IReadOnlyList<string>>
        {
            [Forms.Tablet] = ["نصف قرص", "قرص واحد", "قرصان"],
            [Forms.Capsule] = ["كبسولة واحدة", "كبسولتان"],
            [Forms.Syrup] = ["2.5 مل", "5 مل", "7.5 مل", "10 مل"],
            [Forms.Suspension] = ["1 مل", "2.5 مل", "5 مل", "7.5 مل", "10 مل"],
            [Forms.Mouthwash] = ["10 مل", "15 مل", "20 مل"],
            [Forms.Gel] = ["طبقة رقيقة على المنطقة المصابة"],
            [Forms.Paste] = ["طبقة رقيقة على المنطقة المصابة"],
        },
        ["مرة يومياً", "مرتين يومياً", "3 مرات يومياً", "4 مرات يومياً", "كل 8 ساعات", "كل 12 ساعة", "عند اللزوم"],
        ["يوم واحد", "3 أيام", "5 أيام", "7 أيام", "10 أيام", "14 يوماً", "حتى انتهاء العبوة"],
        [
            "بعد الأكل", "قبل الأكل", "مع الأكل", "قبل الأكل بنصف ساعة", "على معدة فارغة", "عند اللزوم", "إكمال الجرعة كاملة حتى لو تحسّنت الأعراض",
            "مضمضة", "مضمضة لمدة 30 ثانية دون بلع", "عدم الأكل أو الشرب لمدة 30 دقيقة بعدها", "استعمال موضعي", "رجّ الزجاجة قبل الاستخدام",
            "تجنّب الكحوليات أثناء العلاج", "الجرعة حسب وزن الطفل",
        ],
        new Dictionary<string, IReadOnlyList<string>>
        {
            [Forms.Tablet] = Oral,
            [Forms.Capsule] = Oral,
            [Forms.Syrup] = Liquid,
            [Forms.Suspension] = Liquid,
            [Forms.Mouthwash] = ["مضمضة", "مضمضة لمدة 30 ثانية دون بلع", "عدم الأكل أو الشرب لمدة 30 دقيقة بعدها"],
            [Forms.Gel] = Topical,
            [Forms.Paste] = Topical,
        });

    public static readonly PrescriptionCatalogDto Document = new(Categories, Products, Choices);

    private static readonly Dictionary<string, CatalogProductDto> ByCode = Products.ToDictionary(p => p.Code, StringComparer.Ordinal);

    public static CatalogProductDto? Find(string code) => ByCode.GetValueOrDefault(code);

    /// <summary>A catalog item's medication name must be one of its product's variant names (no free text behind a catalog code).</summary>
    public static bool IsValid(string code, string medicationName) =>
        Find(code) is { } product && product.Variants.Any(v => string.Equals(v.DisplayName, medicationName.Trim(), StringComparison.Ordinal));

    private static CatalogProductDto Product(string code, string brand, string generic, string manufacturer, string category, string form, bool pediatric,
        string[] strengths, string dose, string frequency, string duration, IReadOnlyList<string> instructions) =>
        new(code, brand, generic, manufacturer, category, form, pediatric,
            strengths.Select(s => new CatalogVariantDto(s, s.Length == 0 ? brand : $"{brand} {s}")).ToList(), dose, frequency, duration, instructions);
}
