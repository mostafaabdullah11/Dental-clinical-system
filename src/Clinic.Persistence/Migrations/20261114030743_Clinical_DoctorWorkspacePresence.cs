using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Persistence.Migrations
{
    /// <summary>
    /// Owner decision 2026-11-14: which patient file a Doctor has open right now, for the Daily Sheet's red «الملف مفتوح عند الطبيب»
    /// row. Presence only (one reusable row per Doctor and patient); no appointment, Arrival, Visit or financial data changes.
    /// </summary>
    public partial class Clinical_DoctorWorkspacePresence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "doctor_workspace_presence",
                schema: "clinical",
                columns: table => new
                {
                    doctor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    visit_id = table.Column<Guid>(type: "uuid", nullable: true),
                    opened_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_doctor_workspace_presence", x => new { x.doctor_id, x.patient_id });
                    table.ForeignKey(
                        name: "fk_doctor_workspace_presence_visit_visit_id",
                        column: x => x.visit_id,
                        principalSchema: "clinical",
                        principalTable: "visits",
                        principalColumn: "id");
                });

            migrationBuilder.CreateIndex(
                name: "ix_doctor_workspace_presence_last_seen_at",
                schema: "clinical",
                table: "doctor_workspace_presence",
                column: "last_seen_at",
                filter: "closed_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_doctor_workspace_presence_visit_id",
                schema: "clinical",
                table: "doctor_workspace_presence",
                column: "visit_id");

            migrationBuilder.Sql(MigrationSql.Read("Clinical_DoctorWorkspacePresence.up.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "doctor_workspace_presence",
                schema: "clinical");
        }
    }
}
