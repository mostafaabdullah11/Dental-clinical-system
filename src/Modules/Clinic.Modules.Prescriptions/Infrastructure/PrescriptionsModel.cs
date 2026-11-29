using Clinic.Modules.Prescriptions.Domain;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Modules.Prescriptions.Infrastructure;

internal static class PrescriptionsModel
{
    public const string Schema = "prescriptions";
    public const string LocalMedicationKeyIndex = "ux_local_medications_normalized_key";

    public static void Configure(ModelBuilder model, bool catalog = true, bool localCatalog = true)
    {
        if (localCatalog)
        {
            model.Entity<LocalMedication>(e =>
            {
                e.ToTable("local_medications", Schema);
                e.HasKey(x => x.Id);
                e.Property(x => x.Category).HasMaxLength(32);
                e.Property(x => x.Name).HasMaxLength(120);
                e.Property(x => x.Form).HasMaxLength(16);
                e.Property(x => x.Strength).HasMaxLength(60);
                e.Property(x => x.NormalizedKey).HasMaxLength(200);
                e.HasIndex(x => x.NormalizedKey).IsUnique().HasDatabaseName(LocalMedicationKeyIndex);
                e.HasIndex(x => x.Category);
            });
        }

        model.Entity<Prescription>(e =>
        {
            e.ToTable("prescriptions", Schema);
            e.HasKey(x => x.Id);
            e.Property(x => x.GeneralNotes).HasMaxLength(2000);
            e.Property(x => x.RowVersion).IsRowVersion().HasColumnName("xmin").HasColumnType("xid");
            e.HasIndex(x => new { x.PatientId, x.CreatedAt }).IsDescending(false, true);
            e.HasIndex(x => x.VisitId);
        });

        model.Entity<PrescriptionItem>(e =>
        {
            e.ToTable("prescription_items", Schema);
            e.HasKey(x => x.Id);
            e.Property(x => x.MedicationName).HasMaxLength(200);
            e.Property(x => x.Dosage).HasMaxLength(200);
            e.Property(x => x.Frequency).HasMaxLength(200);
            e.Property(x => x.Duration).HasMaxLength(200);
            e.Property(x => x.Instructions).HasMaxLength(1000);
            if (catalog)
            {
                e.Property(x => x.CatalogCode).HasMaxLength(64);
            }
            else
            {
                e.Ignore(x => x.CatalogCode);
            }

            e.HasOne<Prescription>().WithMany().HasForeignKey(x => x.PrescriptionId).OnDelete(DeleteBehavior.NoAction);
            e.HasIndex(x => x.PrescriptionId);
        });
    }
}
