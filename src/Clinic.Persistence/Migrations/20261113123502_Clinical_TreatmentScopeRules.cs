using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Clinic.Persistence.Migrations
{
    /// <summary>
    /// Owner decisions 2026-11-13: catalog rules only — Fixed / Removable Prosthetics on teeth only, cleaning and cosmetic procedures
    /// on the whole mouth (no tooth or area chosen), Orthodontics with one or more of upper arch / lower arch / appliance. Data only:
    /// no schema change, no case or price touched.
    /// </summary>
    public partial class Clinical_TreatmentScopeRules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(MigrationSql.Read("Clinical_TreatmentScopeRules.up.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE clinical.procedure_types SET option_definition = '{"teeth":"required","fields":[{"name":"material","kind":"enum","values":["PorcelainPFM","Zirconia","Emax"],"required":true}]}' WHERE code = 'FixedProsthetics';
                UPDATE clinical.procedure_types SET option_definition = '{"teeth":"optional","fields":[{"name":"type","kind":"enum","values":["Complete","Partial"],"required":true},{"name":"material","kind":"enum","values":["FlexibleAcrylic","StandardAcrylic"],"required":true}]}' WHERE code = 'RemovableProsthetics';
                UPDATE clinical.procedure_types SET option_definition = '{"teeth":"optional","fields":[]}' WHERE code IN ('ScalingCleaning', 'DeepCleaning', 'Polishing');
                UPDATE clinical.procedure_types SET option_definition = '{"teeth":"optional","fields":[{"name":"quality","kind":"enum","values":["Basic","HighQuality"],"required":true}]}' WHERE code = 'LaserBleaching';
                UPDATE clinical.procedure_types SET option_definition = '{"teeth":"none","fields":[{"name":"area","kind":"enum","values":["UpperArch","LowerArch","Appliance"],"required":true},{"name":"appliance_type","kind":"text","requiredWhen":{"field":"area","equals":"Appliance"},"allowedWhen":{"field":"area","equals":"Appliance"}}]}' WHERE code = 'Orthodontics';
                """);
        }
    }
}
