using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Prescriptions_LocalMedications : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "local_medications",
                schema: "prescriptions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    category = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    form = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    strength = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    normalized_key = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_local_medications", x => x.id);
                    table.ForeignKey(
                        name: "fk_local_medications_users_created_by_user_id",
                        column: x => x.created_by_user_id,
                        principalSchema: "identity",
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateIndex(
                name: "ix_local_medications_category",
                schema: "prescriptions",
                table: "local_medications",
                column: "category");

            migrationBuilder.CreateIndex(
                name: "ix_local_medications_created_by_user_id",
                schema: "prescriptions",
                table: "local_medications",
                column: "created_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ux_local_medications_normalized_key",
                schema: "prescriptions",
                table: "local_medications",
                column: "normalized_key",
                unique: true);

            migrationBuilder.Sql(MigrationSql.Read("Prescriptions_LocalMedications.up.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "local_medications",
                schema: "prescriptions");
        }
    }
}
