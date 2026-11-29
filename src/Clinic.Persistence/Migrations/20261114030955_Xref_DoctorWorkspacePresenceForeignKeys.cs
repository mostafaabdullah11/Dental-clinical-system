using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Persistence.Migrations
{
    /// <summary>Owner decision 2026-11-14: the Doctor's open-file presence row points at a real Doctor and patient (ON DELETE NO ACTION).</summary>
    public partial class Xref_DoctorWorkspacePresenceForeignKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_doctor_workspace_presence_patient_id",
                schema: "clinical",
                table: "doctor_workspace_presence",
                column: "patient_id");

            migrationBuilder.AddForeignKey(
                name: "fk_doctor_workspace_presence_doctors_doctor_id",
                schema: "clinical",
                table: "doctor_workspace_presence",
                column: "doctor_id",
                principalSchema: "staff",
                principalTable: "doctors",
                principalColumn: "id");

            migrationBuilder.AddForeignKey(
                name: "fk_doctor_workspace_presence_patients_patient_id",
                schema: "clinical",
                table: "doctor_workspace_presence",
                column: "patient_id",
                principalSchema: "patients",
                principalTable: "patients",
                principalColumn: "id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_doctor_workspace_presence_doctors_doctor_id",
                schema: "clinical",
                table: "doctor_workspace_presence");

            migrationBuilder.DropForeignKey(
                name: "fk_doctor_workspace_presence_patients_patient_id",
                schema: "clinical",
                table: "doctor_workspace_presence");

            migrationBuilder.DropIndex(
                name: "ix_doctor_workspace_presence_patient_id",
                schema: "clinical",
                table: "doctor_workspace_presence");
        }
    }
}
