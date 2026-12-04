using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Persistence.Migrations
{
    /// <summary>
    /// Owner decision O47 (2026-12-04): adjustment kind Settlement — the Manager's confirmed settlement of a balance already settled outside
    /// the system; always negative; not a payment (no collection, no Doctor share, no commission). Additive.
    /// </summary>
    public partial class Finance_ChargeSettlement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_charge_adjustments_delta",
                schema: "finance",
                table: "charge_adjustments");

            migrationBuilder.DropCheckConstraint(
                name: "ck_charge_adjustments_kind",
                schema: "finance",
                table: "charge_adjustments");

            migrationBuilder.AddCheckConstraint(
                name: "ck_charge_adjustments_delta",
                schema: "finance",
                table: "charge_adjustments",
                sql: "amount_delta <> 0 AND (adjustment_kind <> 'OrthoTermsChange' OR amount_delta > 0) AND (adjustment_kind <> 'Settlement' OR amount_delta < 0)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_charge_adjustments_kind",
                schema: "finance",
                table: "charge_adjustments",
                sql: "adjustment_kind IN ('DiscountCorrection', 'PriceCorrection', 'OrthoTermsChange', 'Settlement')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_charge_adjustments_delta",
                schema: "finance",
                table: "charge_adjustments");

            migrationBuilder.DropCheckConstraint(
                name: "ck_charge_adjustments_kind",
                schema: "finance",
                table: "charge_adjustments");

            migrationBuilder.AddCheckConstraint(
                name: "ck_charge_adjustments_delta",
                schema: "finance",
                table: "charge_adjustments",
                sql: "amount_delta <> 0 AND (adjustment_kind <> 'OrthoTermsChange' OR amount_delta > 0)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_charge_adjustments_kind",
                schema: "finance",
                table: "charge_adjustments",
                sql: "adjustment_kind IN ('DiscountCorrection', 'PriceCorrection', 'OrthoTermsChange')");
        }
    }
}
