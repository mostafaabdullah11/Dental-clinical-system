using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Persistence.Migrations
{
    /// <summary>
    /// Owner decision 2026-11-29: Patients.LegacyImport — the Manager's import of the clinic's old daily sheet. Data only; MANAGER only.
    /// </summary>
    public partial class Identity_PatientsLegacyImportPermission : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(MigrationSql.Read("Identity_PatientsLegacyImportPermission.up.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM identity.role_permissions WHERE permission_key = 'Patients.LegacyImport';
                DELETE FROM identity.permissions WHERE key = 'Patients.LegacyImport';
                """);
        }
    }
}
