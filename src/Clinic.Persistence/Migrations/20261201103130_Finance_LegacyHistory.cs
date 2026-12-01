using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Persistence.Migrations
{
    /// <summary>
    /// Owner decision O45 (2026-12-01): history of the old daily sheet — read-only history rows, verified opening balances as LegacyBalance charges (no Visit, no Doctor: no Doctor share, Lab or commission), import batches; insert-only (grants + guard triggers).
    /// </summary>
    public partial class Finance_LegacyHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_patient_charges_kind",
                schema: "finance",
                table: "patient_charges");

            migrationBuilder.DropCheckConstraint(
                name: "ck_patient_charges_kind_columns",
                schema: "finance",
                table: "patient_charges");

            migrationBuilder.AlterColumn<Guid>(
                name: "visit_id",
                schema: "finance",
                table: "patient_charges",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.CreateTable(
                name: "legacy_import_batches",
                schema: "finance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    idempotency_key = table.Column<Guid>(type: "uuid", nullable: false),
                    source_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    entry_count = table.Column<int>(type: "integer", nullable: false),
                    opening_balance_count = table.Column<int>(type: "integer", nullable: false),
                    opening_balance_total = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    imported_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    imported_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_legacy_import_batches", x => x.id);
                    table.CheckConstraint("ck_legacy_import_batches_counts", "entry_count >= 0 AND opening_balance_count >= 0 AND opening_balance_total >= 0");
                    table.CheckConstraint("ck_legacy_import_batches_sha", "source_sha256 ~ '^[0-9a-f]{64}$'");
                });

            migrationBuilder.CreateTable(
                name: "legacy_history_entries",
                schema: "finance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    batch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_sheet = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    source_row = table.Column<int>(type: "integer", nullable: false),
                    occurred_on = table.Column<DateOnly>(type: "date", nullable: false),
                    row_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    procedure_text = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    doctor_label = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    sales_label = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    exam_fee = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true),
                    cash = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true),
                    instapay_card = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true),
                    cost = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true),
                    remaining = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_legacy_history_entries", x => x.id);
                    table.CheckConstraint("ck_legacy_history_entries_amounts", "(exam_fee IS NULL OR exam_fee >= 0) AND (cash IS NULL OR cash >= 0) AND (instapay_card IS NULL OR instapay_card >= 0) AND (cost IS NULL OR cost >= 0) AND (remaining IS NULL OR remaining >= 0)");
                    table.CheckConstraint("ck_legacy_history_entries_row_type", "row_type IN ('Treatment', 'Payment', 'Examination', 'NoMoney')");
                    table.CheckConstraint("ck_legacy_history_entries_source_row", "source_row > 0");
                    table.ForeignKey(
                        name: "fk_legacy_history_entries_legacy_import_batches_batch_id",
                        column: x => x.batch_id,
                        principalSchema: "finance",
                        principalTable: "legacy_import_batches",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "legacy_opening_balances",
                schema: "finance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    batch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    charge_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    as_of = table.Column<DateOnly>(type: "date", nullable: false),
                    basis = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    source_refs = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_legacy_opening_balances", x => x.id);
                    table.CheckConstraint("ck_legacy_opening_balances_amount", "amount > 0");
                    table.CheckConstraint("ck_legacy_opening_balances_basis", "basis IN ('WrittenRemaining', 'ImpliedRemaining')");
                    table.ForeignKey(
                        name: "fk_legacy_opening_balances_charges_charge_patient",
                        columns: x => new { x.charge_id, x.patient_id },
                        principalSchema: "finance",
                        principalTable: "patient_charges",
                        principalColumns: new[] { "id", "patient_id" });
                    table.ForeignKey(
                        name: "fk_legacy_opening_balances_legacy_import_batches_batch_id",
                        column: x => x.batch_id,
                        principalSchema: "finance",
                        principalTable: "legacy_import_batches",
                        principalColumn: "id");
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_patient_charges_kind",
                schema: "finance",
                table: "patient_charges",
                sql: "charge_kind IN ('Treatment', 'Consultation', 'LegacyBalance')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_patient_charges_kind_columns",
                schema: "finance",
                table: "patient_charges",
                sql: "(charge_kind = 'Treatment' AND visit_id IS NOT NULL AND treatment_case_id IS NOT NULL AND case_work_item_id IS NOT NULL AND performing_doctor_id IS NOT NULL AND doctor_percentage_snapshot IS NOT NULL AND lab_model IS NOT NULL) OR (charge_kind = 'Consultation' AND visit_id IS NOT NULL AND treatment_case_id IS NULL AND case_work_item_id IS NULL AND performing_doctor_id IS NULL AND doctor_percentage_snapshot IS NULL AND lab_model IS NULL) OR (charge_kind = 'LegacyBalance' AND visit_id IS NULL AND treatment_case_id IS NULL AND case_work_item_id IS NULL AND performing_doctor_id IS NULL AND doctor_percentage_snapshot IS NULL AND lab_model IS NULL AND discount_amount = 0)");

            migrationBuilder.CreateIndex(
                name: "ix_legacy_history_entries_batch_id",
                schema: "finance",
                table: "legacy_history_entries",
                column: "batch_id");

            migrationBuilder.CreateIndex(
                name: "ix_legacy_history_entries_patient_id_occurred_on",
                schema: "finance",
                table: "legacy_history_entries",
                columns: new[] { "patient_id", "occurred_on" });

            migrationBuilder.CreateIndex(
                name: "ix_legacy_history_entries_source_sheet_source_row",
                schema: "finance",
                table: "legacy_history_entries",
                columns: new[] { "source_sheet", "source_row" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_legacy_import_batches_idempotency_key",
                schema: "finance",
                table: "legacy_import_batches",
                column: "idempotency_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_legacy_opening_balances_batch_id",
                schema: "finance",
                table: "legacy_opening_balances",
                column: "batch_id");

            migrationBuilder.CreateIndex(
                name: "ix_legacy_opening_balances_charge_id",
                schema: "finance",
                table: "legacy_opening_balances",
                column: "charge_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_legacy_opening_balances_charge_id_patient_id",
                schema: "finance",
                table: "legacy_opening_balances",
                columns: new[] { "charge_id", "patient_id" });

            migrationBuilder.CreateIndex(
                name: "ix_legacy_opening_balances_patient_id",
                schema: "finance",
                table: "legacy_opening_balances",
                column: "patient_id",
                unique: true);

            migrationBuilder.Sql(MigrationSql.Read("Finance_LegacyHistory.up.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS trg_patient_charges_legacy_record ON finance.patient_charges;
                DROP FUNCTION IF EXISTS finance.tg_patient_charges_legacy_record();
                """);

            migrationBuilder.DropTable(
                name: "legacy_history_entries",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "legacy_opening_balances",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "legacy_import_batches",
                schema: "finance");

            migrationBuilder.DropCheckConstraint(
                name: "ck_patient_charges_kind",
                schema: "finance",
                table: "patient_charges");

            migrationBuilder.DropCheckConstraint(
                name: "ck_patient_charges_kind_columns",
                schema: "finance",
                table: "patient_charges");

            migrationBuilder.AlterColumn<Guid>(
                name: "visit_id",
                schema: "finance",
                table: "patient_charges",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_patient_charges_kind",
                schema: "finance",
                table: "patient_charges",
                sql: "charge_kind IN ('Treatment', 'Consultation')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_patient_charges_kind_columns",
                schema: "finance",
                table: "patient_charges",
                sql: "(charge_kind = 'Treatment' AND treatment_case_id IS NOT NULL AND case_work_item_id IS NOT NULL AND performing_doctor_id IS NOT NULL AND doctor_percentage_snapshot IS NOT NULL AND lab_model IS NOT NULL) OR (charge_kind = 'Consultation' AND treatment_case_id IS NULL AND case_work_item_id IS NULL AND performing_doctor_id IS NULL AND doctor_percentage_snapshot IS NULL AND lab_model IS NULL)");
        }
    }
}
