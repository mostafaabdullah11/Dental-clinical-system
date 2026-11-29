using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Persistence.Migrations
{
    /// <summary>Owner correction 2026-11-05: Sales / Reception registers new patients again (Patients.Register); Lead creation is unchanged.</summary>
    public partial class Identity_SalesPatientRegistration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(MigrationSql.Read("Identity_SalesPatientRegistration.up.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM identity.role_permissions rp USING identity.roles r WHERE r.id = rp.role_id AND r.name = 'SALES_RECEPTION' AND rp.permission_key = 'Patients.Register';");
        }
    }
}
