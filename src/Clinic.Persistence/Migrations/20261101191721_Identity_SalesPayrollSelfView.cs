using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Persistence.Migrations
{
    /// <inheritdoc />
    [ApprovedDestructiveMigration("Owner decision 2026-11-01: revoke the SALES_RECEPTION mapping of Payroll.Sales.ReadOwn (one role_permissions "
        + "row; the «راتبي» self-view is removed; no payroll, business or financial data is touched).")]
    public partial class Identity_SalesPayrollSelfView : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(MigrationSql.Read("Identity_SalesPayrollSelfView.up.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("INSERT INTO identity.role_permissions (role_id, permission_key) SELECT r.id, 'Payroll.Sales.ReadOwn' FROM identity.roles r WHERE r.name = 'SALES_RECEPTION';");
        }
    }
}
