using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Persistence.Migrations
{
    /// <summary>
    /// Owner decision 2026-11-03: the Sales / Reception employee a Moderator assigns a directly registered patient to. Nullable (every
    /// earlier patient and every Manager / Lead-converted registration has none); insert-only like the other attribution columns (the
    /// table's column UPDATE grant is unchanged). It is not Original Sales: commission attribution is untouched.
    /// </summary>
    public partial class Patients_ResponsibleSales : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "responsible_sales_employee_id",
                schema: "patients",
                table: "patient_contacts",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_patient_contacts_responsible_sales_employee_id",
                schema: "patients",
                table: "patient_contacts",
                column: "responsible_sales_employee_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_patient_contacts_responsible_sales_employee_id",
                schema: "patients",
                table: "patient_contacts");

            migrationBuilder.DropColumn(
                name: "responsible_sales_employee_id",
                schema: "patients",
                table: "patient_contacts");
        }
    }
}
