using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Persistence.Migrations
{
    /// <summary>
    /// Owner decision O45 (2026-12-01): Finance.LegacyHistory.Import — the Manager's import of the old daily-sheet history. Data only; MANAGER only.
    /// </summary>
    public partial class Identity_LegacyHistoryImportPermission : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {

            migrationBuilder.Sql(MigrationSql.Read("Identity_LegacyHistoryImportPermission.up.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM identity.role_permissions WHERE permission_key = 'Finance.LegacyHistory.Import';
                DELETE FROM identity.permissions WHERE key = 'Finance.LegacyHistory.Import';
                """);


        }
    }
}
