using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Feedback_TextOnlyEntries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<short>(
                name: "rating",
                schema: "feedback",
                table: "feedback_entries",
                type: "smallint",
                nullable: true,
                oldClrType: typeof(short),
                oldType: "smallint");

            migrationBuilder.AddCheckConstraint(
                name: "ck_feedback_entries_content",
                schema: "feedback",
                table: "feedback_entries",
                sql: "(rating IS NOT NULL OR comment IS NOT NULL) AND (source <> 'PatientWeb' OR rating IS NOT NULL)");

            migrationBuilder.Sql(MigrationSql.Read("Feedback_TextOnlyEntries.up.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("REVOKE SELECT (patient_id) ON feedback.feedback_entries FROM clinic_worker; "
                + "REVOKE SELECT (patient_id) ON feedback.feedback_requests FROM clinic_worker;");

            migrationBuilder.DropCheckConstraint(
                name: "ck_feedback_entries_content",
                schema: "feedback",
                table: "feedback_entries");

            migrationBuilder.AlterColumn<short>(
                name: "rating",
                schema: "feedback",
                table: "feedback_entries",
                type: "smallint",
                nullable: false,
                defaultValue: (short)0,
                oldClrType: typeof(short),
                oldType: "smallint",
                oldNullable: true);
        }
    }
}
