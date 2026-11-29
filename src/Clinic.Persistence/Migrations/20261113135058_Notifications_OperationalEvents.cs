using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Persistence.Migrations
{
    /// <summary>
    /// Owner decision 2026-11-13: the operational events Sales / Reception is told about as they happen (a Lead or patient assigned,
    /// a Lead moved away / changed / converted by someone else, an appointment booked / rescheduled / cancelled by someone else, a
    /// Doctor's next appointment, a working-hours change, a balance left by a finalized Visit). Only the type CHECK widens: no row,
    /// column or grant changes, and the seven planned reminder types are untouched.
    /// </summary>
    public partial class Notifications_OperationalEvents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_notifications_type",
                schema: "notifications",
                table: "notifications");

            migrationBuilder.AddCheckConstraint(
                name: "ck_notifications_type",
                schema: "notifications",
                table: "notifications",
                sql: "notification_type IN ('AppointmentTomorrow', 'ImplantFollowUpTomorrow', 'OrthodonticInstallmentDueTomorrow', 'NewDoctorReferral', 'OutstandingPaymentFollowUp', 'PendingFollowUp', 'FeedbackRequestPending', 'LeadAssigned', 'LeadReassignedAway', 'LeadUpdated', 'LeadConverted', 'PatientAssigned', 'AppointmentBooked', 'AppointmentRescheduled', 'AppointmentCancelled', 'DoctorNextAppointment', 'DoctorScheduleChanged', 'PatientBalanceDue')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_notifications_type",
                schema: "notifications",
                table: "notifications");

            migrationBuilder.AddCheckConstraint(
                name: "ck_notifications_type",
                schema: "notifications",
                table: "notifications",
                sql: "notification_type IN ('AppointmentTomorrow', 'ImplantFollowUpTomorrow', 'OrthodonticInstallmentDueTomorrow', 'NewDoctorReferral', 'OutstandingPaymentFollowUp', 'PendingFollowUp', 'FeedbackRequestPending')");
        }
    }
}
