using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Persistence.Migrations
{
    /// <summary>
    /// Owner decision 2026-11-03: the MODERATOR role (intake only) and the Manager-only creation keys; Sales keeps its keys.
    /// </summary>
    public partial class Identity_ModeratorRole : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_roles_name",
                schema: "identity",
                table: "roles");

            migrationBuilder.AddCheckConstraint(
                name: "ck_roles_name",
                schema: "identity",
                table: "roles",
                sql: "name IN ('MANAGER', 'DOCTOR', 'SALES_RECEPTION', 'MODERATOR')");

            migrationBuilder.Sql(MigrationSql.Read("Identity_ModeratorRole.up.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM identity.role_permissions WHERE permission_key IN ('Crm.Leads.Create', 'Patients.Register', 'Intake.SalesEmployees.Read', 'Intake.Leads.Create', 'Intake.Patients.Create', 'Intake.DuplicateCheck'); DELETE FROM identity.permissions WHERE key IN ('Crm.Leads.Create', 'Patients.Register', 'Intake.SalesEmployees.Read', 'Intake.Leads.Create', 'Intake.Patients.Create', 'Intake.DuplicateCheck'); DELETE FROM identity.roles WHERE name = 'MODERATOR';");

            migrationBuilder.DropCheckConstraint(
                name: "ck_roles_name",
                schema: "identity",
                table: "roles");

            migrationBuilder.AddCheckConstraint(
                name: "ck_roles_name",
                schema: "identity",
                table: "roles",
                sql: "name IN ('MANAGER', 'DOCTOR', 'SALES_RECEPTION')");
        }
    }
}
