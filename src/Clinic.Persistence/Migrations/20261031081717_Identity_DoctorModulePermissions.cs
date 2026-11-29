using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Persistence.Migrations
{
    /// <inheritdoc />
    [ApprovedDestructiveMigration("Owner decision 2026-10-31: revoke the DOCTOR mappings of Finance.OwnWork.Read and Payroll.Doctor.ReadOwn "
        + "(two role_permissions rows; no business or financial data is touched).")]
    public partial class Identity_DoctorModulePermissions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(MigrationSql.Read("Identity_DoctorModulePermissions.up.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM identity.role_permissions WHERE permission_key = 'Finance.InstallmentPlan.Set'; DELETE FROM identity.permissions WHERE key = 'Finance.InstallmentPlan.Set'; INSERT INTO identity.role_permissions (role_id, permission_key) SELECT r.id, k.key FROM identity.roles r CROSS JOIN (VALUES ('Finance.OwnWork.Read'), ('Payroll.Doctor.ReadOwn')) AS k(key) WHERE r.name = 'DOCTOR';");
        }
    }
}
