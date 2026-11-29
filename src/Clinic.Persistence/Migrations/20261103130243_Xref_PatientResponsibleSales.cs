using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Xref_PatientResponsibleSales : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddForeignKey(
                name: "fk_patient_contacts_sales_employees_responsible_sales_employee",
                schema: "patients",
                table: "patient_contacts",
                column: "responsible_sales_employee_id",
                principalSchema: "staff",
                principalTable: "sales_employees",
                principalColumn: "id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_patient_contacts_sales_employees_responsible_sales_employee",
                schema: "patients",
                table: "patient_contacts");
        }
    }
}
