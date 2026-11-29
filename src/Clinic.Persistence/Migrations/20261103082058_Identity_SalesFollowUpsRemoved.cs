using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Persistence.Migrations
{
    /// <inheritdoc />
    [ApprovedDestructiveMigration("Owner decision 2026-11-03: revoke the SALES_RECEPTION mapping of Crm.FollowUps.Manage (one role_permissions "
        + "row; the «متابعاتي» manual follow-ups are removed from Sales / Reception; no follow-up, lead or business data is touched).")]
    public partial class Identity_SalesFollowUpsRemoved : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(MigrationSql.Read("Identity_SalesFollowUpsRemoved.up.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("INSERT INTO identity.role_permissions (role_id, permission_key) SELECT r.id, 'Crm.FollowUps.Manage' FROM identity.roles r WHERE r.name = 'SALES_RECEPTION';");
        }
    }
}
