using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Finance_InstallmentPlans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "installment_plan_revisions",
                schema: "finance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    treatment_case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision_number = table.Column<int>(type: "integer", nullable: false),
                    months = table.Column<short>(type: "smallint", nullable: true),
                    entered_by_doctor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    entered_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    entered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_installment_plan_revisions", x => x.id);
                    table.CheckConstraint("ck_installment_plan_revisions_months", "months IS NULL OR months BETWEEN 1 AND 120");
                });

            migrationBuilder.CreateIndex(
                name: "ix_installment_plan_revisions_patient_id",
                schema: "finance",
                table: "installment_plan_revisions",
                column: "patient_id");

            migrationBuilder.CreateIndex(
                name: "ix_installment_plan_revisions_treatment_case_id_revision_number",
                schema: "finance",
                table: "installment_plan_revisions",
                columns: new[] { "treatment_case_id", "revision_number" },
                unique: true);

            migrationBuilder.Sql(MigrationSql.Read("Finance_InstallmentPlans.up.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_installment_plan_revisions_guard ON finance.installment_plan_revisions; DROP FUNCTION IF EXISTS finance.tg_installment_plan_revisions_guard();");

            migrationBuilder.DropTable(
                name: "installment_plan_revisions",
                schema: "finance");
        }
    }
}
