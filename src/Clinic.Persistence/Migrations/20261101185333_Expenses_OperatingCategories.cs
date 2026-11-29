using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Expenses_OperatingCategories : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Owner decision 2026-11-01: the clinic's operating-cost categories (data only; no schema change, nothing deleted or renamed).
            migrationBuilder.Sql(MigrationSql.Read("Expenses_OperatingCategories.up.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Non-destructive: the new categories are retired (expenses may reference them); the earlier flags and order are restored.
            migrationBuilder.Sql("""
                UPDATE expenses.expense_categories SET is_active = false, sales_can_record = false
                 WHERE id::text LIKE '0192f000-0000-7000-8000-0000000001%';
                UPDATE expenses.expense_categories SET is_active = true, sales_can_record = false, sort_order = sort_order - 100
                 WHERE sort_order > 100;
                UPDATE expenses.expense_categories c SET sales_can_record = (c.id IN ('0192f000-0000-7000-8000-000000000008', '0192f000-0000-7000-8000-00000000000b')),
                       sort_order = v.sort_order
                  FROM (VALUES ('0192f000-0000-7000-8000-000000000001'::uuid, 1), ('0192f000-0000-7000-8000-000000000002'::uuid, 2),
                               ('0192f000-0000-7000-8000-000000000003'::uuid, 3), ('0192f000-0000-7000-8000-000000000006'::uuid, 6)) AS v (id, sort_order)
                 WHERE c.id = v.id;
                UPDATE expenses.expense_categories SET sales_can_record = true
                 WHERE id IN ('0192f000-0000-7000-8000-000000000008', '0192f000-0000-7000-8000-00000000000b');
                """);
        }
    }
}
