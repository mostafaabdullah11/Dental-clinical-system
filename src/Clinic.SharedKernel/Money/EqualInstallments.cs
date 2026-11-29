namespace Clinic.SharedKernel.Money;

/// <summary>
/// The one installment rule set (FR-ORT-004 / FR-ORT-007; prosthetic installment plans, Owner decision 2026-10-31), shared so
/// Orthodontics and Finance never diverge: equal monthly amounts and the five derived installment statuses (never stored).
/// </summary>
public static class EqualInstallments
{
    public const string Upcoming = "Upcoming";
    public const string Due = "Due";
    public const string PartiallyPaid = "PartiallyPaid";
    public const string Paid = "Paid";
    public const string Overdue = "Overdue";

    /// <summary>Equal amounts in decimal money, truncated to the piastre; the last absorbs the rounding so Σ = total exactly.</summary>
    public static List<decimal> Split(decimal total, int months)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(months, 1);
        var each = Math.Round(total / months, 2, MidpointRounding.ToZero);
        var list = Enumerable.Repeat(each, months - 1).ToList();
        list.Add(total - each * (months - 1));
        return list;
    }

    public static string StatusOf(decimal remaining, decimal applied, DateOnly dueDate, DateOnly today) =>
        remaining <= 0 ? Paid
        : dueDate < today ? Overdue
        : applied > 0 ? PartiallyPaid
        : dueDate == today ? Due
        : Upcoming;
}
