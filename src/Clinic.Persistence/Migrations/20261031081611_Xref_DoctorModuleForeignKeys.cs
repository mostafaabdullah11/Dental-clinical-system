using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Xref_DoctorModuleForeignKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_installment_plan_revisions_entered_by_doctor_id",
                schema: "finance",
                table: "installment_plan_revisions",
                column: "entered_by_doctor_id");

            migrationBuilder.CreateIndex(
                name: "ix_installment_plan_revisions_entered_by_user_id",
                schema: "finance",
                table: "installment_plan_revisions",
                column: "entered_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_installment_plan_revisions_treatment_case_id_patient_id",
                schema: "finance",
                table: "installment_plan_revisions",
                columns: new[] { "treatment_case_id", "patient_id" });

            migrationBuilder.CreateIndex(
                name: "ix_doctor_working_schedules_updated_by_user_id",
                schema: "scheduling",
                table: "doctor_working_schedules",
                column: "updated_by_user_id");

            migrationBuilder.AddForeignKey(
                name: "fk_doctor_working_schedules_doctors_doctor_id",
                schema: "scheduling",
                table: "doctor_working_schedules",
                column: "doctor_id",
                principalSchema: "staff",
                principalTable: "doctors",
                principalColumn: "id");

            migrationBuilder.AddForeignKey(
                name: "fk_doctor_working_schedules_users_updated_by_user_id",
                schema: "scheduling",
                table: "doctor_working_schedules",
                column: "updated_by_user_id",
                principalSchema: "identity",
                principalTable: "users",
                principalColumn: "id");

            migrationBuilder.AddForeignKey(
                name: "fk_installment_plan_revisions_cases_case_patient",
                schema: "finance",
                table: "installment_plan_revisions",
                columns: new[] { "treatment_case_id", "patient_id" },
                principalSchema: "clinical",
                principalTable: "treatment_cases",
                principalColumns: new[] { "id", "patient_id" });

            migrationBuilder.AddForeignKey(
                name: "fk_installment_plan_revisions_doctors_entered_by_doctor_id",
                schema: "finance",
                table: "installment_plan_revisions",
                column: "entered_by_doctor_id",
                principalSchema: "staff",
                principalTable: "doctors",
                principalColumn: "id");

            migrationBuilder.AddForeignKey(
                name: "fk_installment_plan_revisions_users_entered_by_user_id",
                schema: "finance",
                table: "installment_plan_revisions",
                column: "entered_by_user_id",
                principalSchema: "identity",
                principalTable: "users",
                principalColumn: "id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_doctor_working_schedules_doctors_doctor_id",
                schema: "scheduling",
                table: "doctor_working_schedules");

            migrationBuilder.DropForeignKey(
                name: "fk_doctor_working_schedules_users_updated_by_user_id",
                schema: "scheduling",
                table: "doctor_working_schedules");

            migrationBuilder.DropForeignKey(
                name: "fk_installment_plan_revisions_cases_case_patient",
                schema: "finance",
                table: "installment_plan_revisions");

            migrationBuilder.DropForeignKey(
                name: "fk_installment_plan_revisions_doctors_entered_by_doctor_id",
                schema: "finance",
                table: "installment_plan_revisions");

            migrationBuilder.DropForeignKey(
                name: "fk_installment_plan_revisions_users_entered_by_user_id",
                schema: "finance",
                table: "installment_plan_revisions");

            migrationBuilder.DropIndex(
                name: "ix_installment_plan_revisions_entered_by_doctor_id",
                schema: "finance",
                table: "installment_plan_revisions");

            migrationBuilder.DropIndex(
                name: "ix_installment_plan_revisions_entered_by_user_id",
                schema: "finance",
                table: "installment_plan_revisions");

            migrationBuilder.DropIndex(
                name: "ix_installment_plan_revisions_treatment_case_id_patient_id",
                schema: "finance",
                table: "installment_plan_revisions");

            migrationBuilder.DropIndex(
                name: "ix_doctor_working_schedules_updated_by_user_id",
                schema: "scheduling",
                table: "doctor_working_schedules");
        }
    }
}
