using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Persistence.Migrations
{
    /// <summary>
    /// Owner decision 2026-11-13: an Orthodontics case may cover several of upper arch / lower arch / appliance. <c>areas</c> holds every
    /// selected value; <c>area</c> stays the first one. Existing one-option cases are kept as they are: each gets <c>areas = [area]</c>.
    /// No case, charge, term or installment row is touched.
    /// </summary>
    public partial class Orthodontics_MultiArea : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_ortho_cases_appliance",
                schema: "orthodontics",
                table: "ortho_cases");

            migrationBuilder.AddColumn<string[]>(
                name: "areas",
                schema: "orthodontics",
                table: "ortho_cases",
                type: "text[]",
                nullable: false,
                defaultValue: new string[0]);

            // Earlier cases selected exactly one option.
            migrationBuilder.Sql("UPDATE orthodontics.ortho_cases SET areas = ARRAY[area]::text[];");

            migrationBuilder.AddCheckConstraint(
                name: "ck_ortho_cases_appliance",
                schema: "orthodontics",
                table: "ortho_cases",
                sql: "('Appliance' = ANY (areas)) = (appliance_type IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_ortho_cases_areas",
                schema: "orthodontics",
                table: "ortho_cases",
                sql: "cardinality(areas) >= 1 AND areas <@ ARRAY['UpperArch', 'LowerArch', 'Appliance']::text[] AND area = areas[1]");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_ortho_cases_appliance",
                schema: "orthodontics",
                table: "ortho_cases");

            migrationBuilder.DropCheckConstraint(
                name: "ck_ortho_cases_areas",
                schema: "orthodontics",
                table: "ortho_cases");

            migrationBuilder.DropColumn(
                name: "areas",
                schema: "orthodontics",
                table: "ortho_cases");

            migrationBuilder.AddCheckConstraint(
                name: "ck_ortho_cases_appliance",
                schema: "orthodontics",
                table: "ortho_cases",
                sql: "(area = 'Appliance') = (appliance_type IS NOT NULL)");
        }
    }
}
