using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Persistence.Migrations
{
    /// <summary>
    /// Owner decision 2026-11-29: patients imported by the Manager from the clinic's old daily sheet (legacy_import) may have neither a date of
    /// birth nor a recorded age — the old sheet never recorded one and nothing is invented. Every other patient still needs one of the two.
    /// Additive: existing rows get legacy_import = false and keep satisfying the constraint.
    /// </summary>
    public partial class Patients_LegacyImportWithoutAge : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_patients_dob_or_age",
                schema: "patients",
                table: "patients");

            migrationBuilder.AddColumn<bool>(
                name: "legacy_import",
                schema: "patients",
                table: "patients",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddCheckConstraint(
                name: "ck_patients_dob_or_age",
                schema: "patients",
                table: "patients",
                sql: "date_of_birth IS NOT NULL OR age_years_recorded IS NOT NULL OR legacy_import");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_patients_dob_or_age",
                schema: "patients",
                table: "patients");

            migrationBuilder.DropColumn(
                name: "legacy_import",
                schema: "patients",
                table: "patients");

            migrationBuilder.AddCheckConstraint(
                name: "ck_patients_dob_or_age",
                schema: "patients",
                table: "patients",
                sql: "date_of_birth IS NOT NULL OR age_years_recorded IS NOT NULL");
        }
    }
}
