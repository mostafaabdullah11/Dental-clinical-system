using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Persistence.Migrations
{
    /// <summary>
    /// Owner decision 2026-11-21 («مصاريف زراعة»): an Implant revision's three parts — implant fixture, accessories, abutment. All null (every
    /// earlier revision; Fixed / Removable Prosthetics) or all present, each ≥ 0 and adding up exactly to <c>amount</c> (CHECK). The table stays
    /// insert-only (append-only revisions); nothing is back-filled or invented for earlier implants.
    /// </summary>
    public partial class Finance_ImplantCostParts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "abutment_amount",
                schema: "finance",
                table: "fixed_lab_revisions",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "accessories_amount",
                schema: "finance",
                table: "fixed_lab_revisions",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "implant_fixture_amount",
                schema: "finance",
                table: "fixed_lab_revisions",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_fixed_lab_revisions_implant_parts",
                schema: "finance",
                table: "fixed_lab_revisions",
                sql: "(implant_fixture_amount IS NULL AND accessories_amount IS NULL AND abutment_amount IS NULL) OR (implant_fixture_amount IS NOT NULL AND accessories_amount IS NOT NULL AND abutment_amount IS NOT NULL AND implant_fixture_amount >= 0 AND accessories_amount >= 0 AND abutment_amount >= 0 AND amount = implant_fixture_amount + accessories_amount + abutment_amount)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_fixed_lab_revisions_implant_parts",
                schema: "finance",
                table: "fixed_lab_revisions");

            migrationBuilder.DropColumn(
                name: "abutment_amount",
                schema: "finance",
                table: "fixed_lab_revisions");

            migrationBuilder.DropColumn(
                name: "accessories_amount",
                schema: "finance",
                table: "fixed_lab_revisions");

            migrationBuilder.DropColumn(
                name: "implant_fixture_amount",
                schema: "finance",
                table: "fixed_lab_revisions");
        }
    }
}
