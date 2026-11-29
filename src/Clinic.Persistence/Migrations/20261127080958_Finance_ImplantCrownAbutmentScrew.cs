using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Persistence.Migrations
{
    /// <summary>
    /// Owner decision 2026-11-27 («مصاريف زراعة» = Crown / Abutment / Screw): three NEW nullable part columns on the insert-only revisions —
    /// all null, or all present, each ≥ 0 and adding up exactly to <c>amount</c> (CHECK). Additive only: the earlier parts
    /// (implant_fixture_amount / accessories_amount / abutment_amount = «سعر الزرعة» / «الأكسسوريز» / «سعر الطربوش») stay as they are and are
    /// never copied or relabelled, since the Owner did not confirm they are the same components; a revision never carries both breakdowns.
    /// </summary>
    public partial class Finance_ImplantCrownAbutmentScrew : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "abutment_part_amount",
                schema: "finance",
                table: "fixed_lab_revisions",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "crown_part_amount",
                schema: "finance",
                table: "fixed_lab_revisions",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "screw_part_amount",
                schema: "finance",
                table: "fixed_lab_revisions",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_fixed_lab_revisions_crown_abutment_screw",
                schema: "finance",
                table: "fixed_lab_revisions",
                sql: "(crown_part_amount IS NULL AND abutment_part_amount IS NULL AND screw_part_amount IS NULL) OR (crown_part_amount IS NOT NULL AND abutment_part_amount IS NOT NULL AND screw_part_amount IS NOT NULL AND crown_part_amount >= 0 AND abutment_part_amount >= 0 AND screw_part_amount >= 0 AND amount = crown_part_amount + abutment_part_amount + screw_part_amount)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_fixed_lab_revisions_single_breakdown",
                schema: "finance",
                table: "fixed_lab_revisions",
                sql: "crown_part_amount IS NULL OR implant_fixture_amount IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_fixed_lab_revisions_crown_abutment_screw",
                schema: "finance",
                table: "fixed_lab_revisions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_fixed_lab_revisions_single_breakdown",
                schema: "finance",
                table: "fixed_lab_revisions");

            migrationBuilder.DropColumn(
                name: "abutment_part_amount",
                schema: "finance",
                table: "fixed_lab_revisions");

            migrationBuilder.DropColumn(
                name: "crown_part_amount",
                schema: "finance",
                table: "fixed_lab_revisions");

            migrationBuilder.DropColumn(
                name: "screw_part_amount",
                schema: "finance",
                table: "fixed_lab_revisions");
        }
    }
}
