using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Scheduling_DoctorWorkingHours : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "doctor_working_schedules",
                schema: "scheduling",
                columns: table => new
                {
                    doctor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_doctor_working_schedules", x => x.doctor_id);
                });

            migrationBuilder.CreateTable(
                name: "doctor_working_hours",
                schema: "scheduling",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    doctor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    weekday = table.Column<short>(type: "smallint", nullable: false),
                    start_time = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    end_time = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    withdrawn_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_doctor_working_hours", x => x.id);
                    table.CheckConstraint("ck_doctor_working_hours_order", "end_time > start_time");
                    table.CheckConstraint("ck_doctor_working_hours_weekday", "weekday BETWEEN 0 AND 6");
                    table.ForeignKey(
                        name: "fk_doctor_working_hours_doctor_working_schedules_doctor_id",
                        column: x => x.doctor_id,
                        principalSchema: "scheduling",
                        principalTable: "doctor_working_schedules",
                        principalColumn: "doctor_id");
                });

            migrationBuilder.CreateIndex(
                name: "ix_doctor_working_hours_doctor_id_weekday",
                schema: "scheduling",
                table: "doctor_working_hours",
                columns: new[] { "doctor_id", "weekday" });

            migrationBuilder.Sql(MigrationSql.Read("Scheduling_DoctorWorkingHours.up.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "doctor_working_hours",
                schema: "scheduling");

            migrationBuilder.DropTable(
                name: "doctor_working_schedules",
                schema: "scheduling");
        }
    }
}
