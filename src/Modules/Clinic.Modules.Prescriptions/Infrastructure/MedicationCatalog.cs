using System.Text.RegularExpressions;
using Clinic.Modules.Prescriptions.Domain;
using Clinic.Modules.Prescriptions.Features.Doctor;
using Clinic.SharedKernel.Errors;
using Clinic.SharedKernel.Persistence;
using Clinic.SharedKernel.Security;
using Clinic.SharedKernel.Time;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Modules.Prescriptions.Infrastructure;

/// <summary>
/// The effective medication catalog (Owner decision 2026-11-01) = the reviewed built-in catalog + the medicines the clinic added
/// (prescriptions.local_medications). Built-in rows are never copied into the database. A prescription item that names a catalog
/// code is validated against whichever part owns the code.
/// </summary>
internal sealed partial class MedicationCatalog(DbContext db, ICurrentActor actor, IClock clock)
{
    public const string LocalPrefix = "local:";

    public const string DuplicateCode = "prescription.medicine_exists";

    public static string LocalCode(Guid id) => LocalPrefix + id.ToString("N");

    /// <summary>The catalog categories plus «أدوية الأطفال»: the categories a clinic-added medicine may be filed under.</summary>
    public static IReadOnlyList<string> LocalCategories { get; } =
        [.. PrescriptionCatalog.Categories.Select(c => c.Code), PrescriptionCatalog.PediatricCategory];

    public async Task<PrescriptionCatalogDto> DocumentAsync(CancellationToken ct)
    {
        var local = await db.Set<LocalMedication>().AsNoTracking().OrderBy(m => m.Name).ThenBy(m => m.Strength).ToListAsync(ct);
        var document = PrescriptionCatalog.Document;
        return document with { Products = [.. document.Products, .. local.Select(ToProduct)] };
    }

    /// <summary>«إضافة علاج غير موجود»: one reusable medicine; the same form + name + strength (built-in or local) is refused (409).</summary>
    public async Task<CatalogProductDto> AddAsync(AddMedicineRequest body, CancellationToken ct)
    {
        var name = Collapse(body.Name);
        var strength = Collapse(body.Strength);
        var key = Key(body.Form, name, strength);
        var builtIn = PrescriptionCatalog.Products.Any(p => p.Variants.Any(v => Key(p.Form, p.Brand, v.Strength) == key));
        if (builtIn || await db.Set<LocalMedication>().AnyAsync(m => m.NormalizedKey == key, ct))
        {
            throw AppException.Coded(409, DuplicateCode);
        }

        var row = new LocalMedication
        {
            Id = Guid.CreateVersion7(), Category = body.Category, Name = name, Form = body.Form, Strength = strength, NormalizedKey = key,
            CreatedByUserId = actor.UserId ?? throw AppException.NotFound(), CreatedAt = clock.UtcNow,
        };
        db.Set<LocalMedication>().Add(row);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (DbErrors.IsUniqueViolation(e, PrescriptionsModel.LocalMedicationKeyIndex))
        {
            throw AppException.Coded(409, DuplicateCode); // a concurrent request added the same medicine first
        }

        return ToProduct(row);
    }

    /// <summary>A catalog item must name an existing product and one of its variants (built-in or local); null code = legacy free text.</summary>
    public async Task RequireValidItemsAsync(IReadOnlyList<MedicationItemInput> items, CancellationToken ct)
    {
        var coded = items.Where(i => !string.IsNullOrWhiteSpace(i.CatalogCode)).Select(i => (Code: i.CatalogCode!.Trim(), Name: i.MedicationName.Trim())).ToList();
        var localIds = new Dictionary<string, Guid>(StringComparer.Ordinal);
        foreach (var (code, name) in coded)
        {
            if (!code.StartsWith(LocalPrefix, StringComparison.Ordinal))
            {
                if (!PrescriptionCatalog.IsValid(code, name))
                {
                    throw InvalidItem();
                }
            }
            else if (Guid.TryParseExact(code[LocalPrefix.Length..], "N", out var id))
            {
                localIds[code] = id;
            }
            else
            {
                throw InvalidItem();
            }
        }

        if (localIds.Count == 0)
        {
            return;
        }

        var ids = localIds.Values.Distinct().ToList();
        var names = await db.Set<LocalMedication>().AsNoTracking().Where(m => ids.Contains(m.Id))
            .ToDictionaryAsync(m => m.Id, m => DisplayName(m.Name, m.Strength), ct);
        if (coded.Any(c => localIds.TryGetValue(c.Code, out var id) && (!names.TryGetValue(id, out var expected) || expected != c.Name)))
        {
            throw InvalidItem();
        }
    }

    private static AppException InvalidItem() => AppException.Coded(422, "prescription.catalog_item_invalid");

    private static string DisplayName(string name, string strength) => $"{name} {strength}";

    private static CatalogProductDto ToProduct(LocalMedication m) => new(
        LocalCode(m.Id), m.Name, string.Empty, string.Empty, m.Category, m.Form, m.Category == PrescriptionCatalog.PediatricCategory,
        [new CatalogVariantDto(m.Strength, DisplayName(m.Name, m.Strength))], string.Empty, string.Empty, string.Empty, [], Local: true);

    private static string Collapse(string value) => Spaces().Replace(value.Trim(), " ");

    /// <summary>form | name | strength, single-spaced and case-insensitive: «Tantum  Verde» = «tantum verde».</summary>
    private static string Key(string form, string name, string strength) =>
        $"{form}|{Collapse(name).ToLowerInvariant()}|{Collapse(strength).ToLowerInvariant().Replace(" ", string.Empty, StringComparison.Ordinal)}";

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
