using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Persistence.Migrations
{
    /// <summary>
    /// Owner decision 2026-11-13: cross-schema keys of the Lead contact history — who recorded the contact (identity.users) and, for
    /// «مهتم وحجز», the appointment that proves the booking (scheduling.appointments). ON DELETE NO ACTION, like every cross-module key.
    /// </summary>
    public partial class Xref_LeadContactForeignKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_lead_contact_attempts_appointment_id",
                schema: "crm",
                table: "lead_contact_attempts",
                column: "appointment_id");

            migrationBuilder.CreateIndex(
                name: "ix_lead_contact_attempts_attempted_by_user_id",
                schema: "crm",
                table: "lead_contact_attempts",
                column: "attempted_by_user_id");

            migrationBuilder.AddForeignKey(
                name: "fk_lead_contact_attempts_appointments_appointment_id",
                schema: "crm",
                table: "lead_contact_attempts",
                column: "appointment_id",
                principalSchema: "scheduling",
                principalTable: "appointments",
                principalColumn: "id");

            migrationBuilder.AddForeignKey(
                name: "fk_lead_contact_attempts_users_attempted_by_user_id",
                schema: "crm",
                table: "lead_contact_attempts",
                column: "attempted_by_user_id",
                principalSchema: "identity",
                principalTable: "users",
                principalColumn: "id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_lead_contact_attempts_appointments_appointment_id",
                schema: "crm",
                table: "lead_contact_attempts");

            migrationBuilder.DropForeignKey(
                name: "fk_lead_contact_attempts_users_attempted_by_user_id",
                schema: "crm",
                table: "lead_contact_attempts");

            migrationBuilder.DropIndex(
                name: "ix_lead_contact_attempts_appointment_id",
                schema: "crm",
                table: "lead_contact_attempts");

            migrationBuilder.DropIndex(
                name: "ix_lead_contact_attempts_attempted_by_user_id",
                schema: "crm",
                table: "lead_contact_attempts");
        }
    }
}
