using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Persistence.Migrations
{
    /// <summary>
    /// Owner decision 2026-11-13: the Daily Sheet key (Reports.DailySheet.Read) for Sales / Reception and the Manager. It carries
    /// patient contact data, so it is never mapped to DOCTOR; the Moderator keeps its intake keys only.
    /// </summary>
    public partial class Identity_OperationsWorkspacePermissions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(MigrationSql.Read("Identity_OperationsWorkspacePermissions.up.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM identity.role_permissions WHERE permission_key = 'Reports.DailySheet.Read';
                DELETE FROM identity.permissions WHERE key = 'Reports.DailySheet.Read';
                """);
        }
    }
}
