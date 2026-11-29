using System.Globalization;
using Clinic.Modules.Crm.Domain;
using Clinic.SharedKernel.Errors;
using Clinic.SharedKernel.Validation;

namespace Clinic.Modules.Crm.Infrastructure;

/// <summary>How many Leads were registered on one clinic-local day.</summary>
public sealed record LeadDayCount(DateOnly Date, int Count);

/// <summary>
/// A month of Lead registrations (Owner decision 2026-11-21): the count for every day that has one, in the clinic timezone. Grouping uses
/// the Lead's ORIGINAL registration time only (<c>created_at</c>, never rewritten), so an edit, a contact or a follow-up date never moves a
/// Lead to another day.
/// </summary>
public sealed record LeadCalendarDto(string Month, int Total, IReadOnlyList<LeadDayCount> Days);

/// <summary>Clinic-local registration dates of Leads (<c>crm.leads.created_at</c>) → UTC ranges, and the per-day counts of a month.</summary>
internal static class LeadRegistrationDates
{
    /// <summary>The Leads registered from <paramref name="from"/> through <paramref name="to"/> (clinic-local days, both inclusive).</summary>
    public static IQueryable<Lead> RegisteredBetween(this IQueryable<Lead> query, DateOnly? from, DateOnly? to, TimeZoneInfo zone)
    {
        if (from is { } f && to is { } t && f > t)
        {
            throw AppException.Validation("from", FieldErrorCodes.Invalid);
        }

        if (from is { } start)
        {
            var since = StartOf(start, zone);
            query = query.Where(l => l.CreatedAt >= since);
        }

        if (to is { } end)
        {
            var before = StartOf(end.AddDays(1), zone);
            query = query.Where(l => l.CreatedAt < before);
        }

        return query;
    }

    /// <summary>"2026-11" → the first and last day of that month; anything else is a 400 on <c>month</c>.</summary>
    public static (DateOnly First, DateOnly Last) Month(string? month)
    {
        if (string.IsNullOrWhiteSpace(month) || !DateOnly.TryParseExact(month.Trim() + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var first))
        {
            throw AppException.Validation("month", FieldErrorCodes.Invalid);
        }

        return (first, first.AddMonths(1).AddDays(-1));
    }

    public static LeadCalendarDto Calendar(DateOnly first, IEnumerable<DateTimeOffset> registeredAt, TimeZoneInfo zone)
    {
        var days = registeredAt.Select(at => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, zone).DateTime))
            .Where(d => d.Year == first.Year && d.Month == first.Month)
            .GroupBy(d => d).OrderBy(g => g.Key).Select(g => new LeadDayCount(g.Key, g.Count())).ToList();
        return new LeadCalendarDto(first.ToString("yyyy-MM", CultureInfo.InvariantCulture), days.Sum(d => d.Count), days);
    }

    /// <summary>The UTC instant at which a clinic-local day begins (daylight-saving aware).</summary>
    public static DateTimeOffset StartOf(DateOnly day, TimeZoneInfo zone)
    {
        var local = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime(); // timestamptz parameters must be UTC
    }
}
