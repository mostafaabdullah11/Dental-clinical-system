using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Persistence.Migrations
{
    /// <summary>
    /// Owner decision 2026-11-21 («+ تسجيل مصروف» on the Daily Sheet): the optional Idempotency-Key of the request that created an expense,
    /// unique when present, so one dialog records one expense even on a retry. Nullable, no back-fill; existing rows are untouched.
    /// </summary>
    public partial class Expenses_IdempotencyKey : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "idempotency_key",
                schema: "expenses",
                table: "clinic_expenses",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_clinic_expenses_idempotency_key",
                schema: "expenses",
                table: "clinic_expenses",
                column: "idempotency_key",
                unique: true,
                filter: "idempotency_key IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_clinic_expenses_idempotency_key",
                schema: "expenses",
                table: "clinic_expenses");

            migrationBuilder.DropColumn(
                name: "idempotency_key",
                schema: "expenses",
                table: "clinic_expenses");
        }
    }
}
