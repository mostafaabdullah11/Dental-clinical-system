using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Xref_LegacyHistoryForeignKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_legacy_import_batches_imported_by_user_id",
                schema: "finance",
                table: "legacy_import_batches",
                column: "imported_by_user_id");

            migrationBuilder.AddForeignKey(
                name: "fk_legacy_history_entries_patients_patient_id",
                schema: "finance",
                table: "legacy_history_entries",
                column: "patient_id",
                principalSchema: "patients",
                principalTable: "patients",
                principalColumn: "id");

            migrationBuilder.AddForeignKey(
                name: "fk_legacy_import_batches_users_imported_by_user_id",
                schema: "finance",
                table: "legacy_import_batches",
                column: "imported_by_user_id",
                principalSchema: "identity",
                principalTable: "users",
                principalColumn: "id");

            migrationBuilder.AddForeignKey(
                name: "fk_legacy_opening_balances_patients_patient_id",
                schema: "finance",
                table: "legacy_opening_balances",
                column: "patient_id",
                principalSchema: "patients",
                principalTable: "patients",
                principalColumn: "id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_legacy_history_entries_patients_patient_id",
                schema: "finance",
                table: "legacy_history_entries");

            migrationBuilder.DropForeignKey(
                name: "fk_legacy_import_batches_users_imported_by_user_id",
                schema: "finance",
                table: "legacy_import_batches");

            migrationBuilder.DropForeignKey(
                name: "fk_legacy_opening_balances_patients_patient_id",
                schema: "finance",
                table: "legacy_opening_balances");

            migrationBuilder.DropIndex(
                name: "ix_legacy_import_batches_imported_by_user_id",
                schema: "finance",
                table: "legacy_import_batches");
        }
    }
}
