using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Persistence.Migrations
{
    /// <summary>
    /// Owner decision 2026-11-21 (Medical History in the registration form): the optional Idempotency-Key of the registration request,
    /// unique when present, so one form registers one patient even on a retry. Nullable, insert-only like the other identity columns.
    /// </summary>
    public partial class Patients_RegistrationKey : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "registration_key",
                schema: "patients",
                table: "patients",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_patients_registration_key",
                schema: "patients",
                table: "patients",
                column: "registration_key",
                unique: true,
                filter: "registration_key IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_patients_registration_key",
                schema: "patients",
                table: "patients");

            migrationBuilder.DropColumn(
                name: "registration_key",
                schema: "patients",
                table: "patients");
        }
    }
}
