using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Persistence.Migrations
{
    /// <summary>
    /// Owner decision 2026-11-13: the Lead workflow. A Lead may be registered by its phone only (the name becomes optional; a Lead
    /// always has a name or a phone), every contact is kept as an insert-only history row with one of the five outcomes, and the
    /// Lead repeats its newest outcome and time. Existing Leads are unchanged (they all have a name; their new columns start NULL).
    /// </summary>
    public partial class Crm_LeadContacts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "name",
                schema: "crm",
                table: "leads",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(200)",
                oldMaxLength: 200);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "last_contact_at",
                schema: "crm",
                table: "leads",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "last_contact_outcome",
                schema: "crm",
                table: "leads",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "lead_contact_attempts",
                schema: "crm",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    lead_id = table.Column<Guid>(type: "uuid", nullable: false),
                    attempted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    attempted_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    outcome = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    next_follow_up_date = table.Column<DateOnly>(type: "date", nullable: true),
                    appointment_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_lead_contact_attempts", x => x.id);
                    table.CheckConstraint("ck_lead_contact_attempts_booking", "(outcome = 'InterestedBooked') = (appointment_id IS NOT NULL)");
                    table.CheckConstraint("ck_lead_contact_attempts_outcome", "outcome IN ('Interested', 'InterestedBooked', 'NoAnswer', 'WhatsAppSent', 'NotInterested')");
                    table.ForeignKey(
                        name: "fk_lead_contact_attempts_leads_lead_id",
                        column: x => x.lead_id,
                        principalSchema: "crm",
                        principalTable: "leads",
                        principalColumn: "id");
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_leads_last_contact",
                schema: "crm",
                table: "leads",
                sql: "(last_contact_outcome IS NULL) = (last_contact_at IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_leads_last_contact_outcome",
                schema: "crm",
                table: "leads",
                sql: "last_contact_outcome IS NULL OR last_contact_outcome IN ('Interested', 'InterestedBooked', 'NoAnswer', 'WhatsAppSent', 'NotInterested')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_leads_name_or_phone",
                schema: "crm",
                table: "leads",
                sql: "name IS NOT NULL OR phone IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_lead_contact_attempts_lead_id_attempted_at",
                schema: "crm",
                table: "lead_contact_attempts",
                columns: new[] { "lead_id", "attempted_at" });

            migrationBuilder.Sql(MigrationSql.Read("Crm_LeadContacts.up.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "lead_contact_attempts",
                schema: "crm");

            migrationBuilder.DropCheckConstraint(
                name: "ck_leads_last_contact",
                schema: "crm",
                table: "leads");

            migrationBuilder.DropCheckConstraint(
                name: "ck_leads_last_contact_outcome",
                schema: "crm",
                table: "leads");

            migrationBuilder.DropCheckConstraint(
                name: "ck_leads_name_or_phone",
                schema: "crm",
                table: "leads");

            migrationBuilder.DropColumn(
                name: "last_contact_at",
                schema: "crm",
                table: "leads");

            migrationBuilder.DropColumn(
                name: "last_contact_outcome",
                schema: "crm",
                table: "leads");

            migrationBuilder.AlterColumn<string>(
                name: "name",
                schema: "crm",
                table: "leads",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "character varying(200)",
                oldMaxLength: 200,
                oldNullable: true);
        }
    }
}
