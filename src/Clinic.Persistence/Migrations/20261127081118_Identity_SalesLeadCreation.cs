using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Persistence.Migrations
{
    /// <summary>
    /// Owner decision 2026-11-27: Sales / Reception creates Leads directly (Crm.Leads.Create), each owned by the creating employee. Data only;
    /// the Moderator intake (Intake.Leads.Create) and the Manager's key are unchanged.
    /// </summary>
    public partial class Identity_SalesLeadCreation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(MigrationSql.Read("Identity_SalesLeadCreation.up.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM identity.role_permissions rp USING identity.roles r
                 WHERE rp.role_id = r.id AND r.name = 'SALES_RECEPTION' AND rp.permission_key = 'Crm.Leads.Create';
                """);
        }
    }
}
