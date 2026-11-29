using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Persistence.Migrations
{
    /// <summary>
    /// Owner decision 2026-11-21: the read-only «مصاريف المعمل» / «مصاريف الزراعة» sheets (Reports.LabExpenses.Read) for Sales / Reception
    /// and the Manager — a narrow, Owner-approved exception to the Lab-information boundary. Never mapped to DOCTOR or MODERATOR; no write key
    /// changes (Fixed Lab revisions stay Finance.FixedLab.Revise, Manager-only).
    /// </summary>
    public partial class Identity_LabExpenseSheetsPermission : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(MigrationSql.Read("Identity_LabExpenseSheetsPermission.up.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM identity.role_permissions WHERE permission_key = 'Reports.LabExpenses.Read';
                DELETE FROM identity.permissions WHERE key = 'Reports.LabExpenses.Read';
                """);
        }
    }
}
