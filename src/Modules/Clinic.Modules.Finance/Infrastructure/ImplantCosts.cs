using Clinic.SharedKernel.Errors;

namespace Clinic.Modules.Finance.Infrastructure;

/// <summary>
/// Owner decision 2026-11-27 — «مصاريف زراعة»: an Implant's internal cost is entered as exactly three parts named «Crown», «Abutment» and
/// «Screw», and its Fixed Lab amount is their sum, computed here on the server. The amount keeps its existing meaning everywhere (Lab-First
/// priority, revisions, reports); the parts only explain it.
/// </summary>
public sealed record ImplantCostParts(decimal Crown, decimal Abutment, decimal Screw)
{
    public decimal Total => Crown + Abutment + Screw;
}

/// <summary>
/// The earlier breakdown (Owner decision 2026-11-21, entered until 2026-11-27): «سعر الزرعة», «الأكسسوريز», «سعر الطربوش». The Owner did not
/// confirm that these are the same cost components as Crown / Abutment / Screw, so they are kept and shown under their own labels — never
/// relabelled, re-split or copied into the new parts.
/// </summary>
public sealed record LegacyImplantCostParts(decimal ImplantFixture, decimal Accessories, decimal Tarboosh)
{
    public decimal Total => ImplantFixture + Accessories + Tarboosh;
}

internal static class FixedLabAmounts
{
    public const string ImplantCode = "Implant";
    public const string CrownField = "crownAmount";
    public const string AbutmentField = "abutmentAmount";
    public const string ScrewField = "screwAmount";

    /// <summary>
    /// The stored amount (and, for an Implant, its three parts). Implant: Crown, Abutment and Screw are all required — a missing part is never
    /// zero, 0 is a real answer — and an <c>amount</c> sent with them must equal their sum. Fixed / Removable Prosthetics: the single
    /// <c>amount</c> as before; parts are refused. Every value is ≥ 0 with at most two decimals (checked by the request validators).
    /// </summary>
    public static (decimal Amount, ImplantCostParts? Parts) Resolve(string procedureCode, decimal? amount, decimal? crown, decimal? abutment,
        decimal? screw)
    {
        if (procedureCode == ImplantCode)
        {
            var missing = new Dictionary<string, string[]>(StringComparer.Ordinal);
            if (crown is null)
            {
                missing[CrownField] = [FieldErrorCodes.Required];
            }

            if (abutment is null)
            {
                missing[AbutmentField] = [FieldErrorCodes.Required];
            }

            if (screw is null)
            {
                missing[ScrewField] = [FieldErrorCodes.Required];
            }

            if (missing.Count > 0)
            {
                throw new AppException(400, ErrorCodes.ValidationFailed, missing);
            }

            var parts = new ImplantCostParts(crown!.Value, abutment!.Value, screw!.Value);
            if (amount is { } sent && sent != parts.Total)
            {
                throw AppException.Validation("amount", FieldErrorCodes.Invalid);
            }

            return (parts.Total, parts);
        }

        if (crown is not null || abutment is not null || screw is not null)
        {
            var field = crown is not null ? CrownField : abutment is not null ? AbutmentField : ScrewField;
            throw AppException.Validation(field, FieldErrorCodes.NotAllowed);
        }

        return amount is { } value ? (value, null) : throw AppException.Validation("amount", FieldErrorCodes.Required);
    }
}
