using Clinic.SharedKernel.Persistence;
using Clinic.SharedKernel.Security;

namespace Clinic.Modules.Prescriptions.Domain;

/// <summary>
/// prescriptions.prescriptions (M while the Visit is editable; guard G1 afterwards). Patient → Visit → Doctor, enforced by
/// composite foreign keys to the Visit's own patient and Doctor. Medication details are C-Clinical: never visible to Sales.
/// </summary>
[MedicalData]
[RestrictedAudit]
internal sealed class Prescription : IAuditable, IRowVersioned
{
    public Guid Id { get; init; }
    public Guid PatientId { get; init; }
    public Guid DoctorId { get; init; }
    public Guid VisitId { get; init; }
    public string? GeneralNotes { get; set; }
    public DateTimeOffset? VoidedAt { get; set; }
    public DateTimeOffset CreatedAt { get; init; }
    public uint RowVersion { get; private set; }
}

/// <summary>prescriptions.prescription_items: soft-removed (<c>removed_at</c>), never deleted.</summary>
[MedicalData]
[RestrictedAudit]
internal sealed class PrescriptionItem : IAuditable
{
    public Guid Id { get; init; }
    public Guid PrescriptionId { get; init; }
    public int SortOrder { get; set; }
    public required string MedicationName { get; set; }
    public string? Dosage { get; set; }
    public string? Frequency { get; set; }
    public string? Duration { get; set; }
    public string? Instructions { get; set; }

    /// <summary>The structured catalog product (Owner decision 2026-11-01); null = an explicit custom (not listed) medicine.</summary>
    public string? CatalogCode { get; set; }

    public DateTimeOffset? RemovedAt { get; set; }
}

/// <summary>
/// prescriptions.local_medications (Owner decision 2026-11-01): a medicine the clinic added to its own catalog through «إضافة علاج غير
/// موجود» — category, name, form and strength. It is reusable by every authorized prescriber, appears beside the built-in catalog and
/// is validated like it; rows are never edited or deleted. <c>NormalizedKey</c> (form | name | strength) keeps one row per medicine.
/// </summary>
internal sealed class LocalMedication : IAuditable
{
    public Guid Id { get; init; }
    public required string Category { get; init; }
    public required string Name { get; init; }
    public required string Form { get; init; }
    public required string Strength { get; init; }
    public required string NormalizedKey { get; init; }
    public Guid CreatedByUserId { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
}
