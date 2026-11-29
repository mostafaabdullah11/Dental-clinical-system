using Clinic.Modules.Crm.Contracts;
using Clinic.Modules.Crm.Domain;
using Clinic.Modules.Crm.Features;
using Clinic.SharedKernel.Errors;
using Clinic.SharedKernel.Paging;
using Clinic.SharedKernel.Validation;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Modules.Crm.Infrastructure;

/// <summary>
/// The Lead list's search, outcome and follow-up filters, its order and its figures — ONE definition for Sales / Reception's
/// «عملائي المحتملون» and the Manager's «كل العملاء المحتملين» (Owner decision 2026-11-21, Sales / Manager unification). Only the set
/// each list starts from differs (the employee's own Leads, or every Lead).
/// </summary>
internal static class LeadListFilters
{
    /// <summary>Name (case-insensitive) or phone contains <paramref name="q"/>, matched literally (LIKE wildcards escaped).</summary>
    public static IQueryable<Lead> Search(this IQueryable<Lead> query, string? q)
    {
        if (string.IsNullOrWhiteSpace(q))
        {
            return query;
        }

        var pattern = "%" + LikePattern.Escape(q.Trim()) + "%";
        return query.Where(l => (l.Name != null && EF.Functions.ILike(l.Name, pattern, @"\")) || (l.Phone != null && EF.Functions.Like(l.Phone, pattern, @"\")));
    }

    /// <summary>The last contact outcome: <c>none</c> (never contacted) or one of the outcome codes.</summary>
    public static IQueryable<Lead> WithOutcome(this IQueryable<Lead> query, string? outcome) =>
        string.IsNullOrWhiteSpace(outcome) ? query : outcome switch
        {
            "none" => query.Where(l => l.LastContactOutcome == null),
            _ when LeadContactOutcomes.All.Contains(outcome) => query.Where(l => l.LastContactOutcome == outcome),
            _ => throw AppException.Validation("outcome", FieldErrorCodes.Invalid),
        };

    /// <summary>The next follow-up date against the clinic's today: due (today or overdue), today, overdue, upcoming or none.</summary>
    public static IQueryable<Lead> WithFollowUp(this IQueryable<Lead> query, string? followUp, DateOnly today) =>
        string.IsNullOrWhiteSpace(followUp) ? query : followUp switch
        {
            "due" => query.Where(l => l.NextFollowUpDate != null && l.NextFollowUpDate <= today),
            "today" => query.Where(l => l.NextFollowUpDate == today),
            "overdue" => query.Where(l => l.NextFollowUpDate != null && l.NextFollowUpDate < today),
            "upcoming" => query.Where(l => l.NextFollowUpDate != null && l.NextFollowUpDate > today),
            "none" => query.Where(l => l.NextFollowUpDate == null),
            _ => throw AppException.Validation("followUp", FieldErrorCodes.Invalid),
        };

    /// <summary>A follow-up list is ordered by its date (oldest first); every other list newest registration first.</summary>
    public static IOrderedQueryable<Lead> InListOrder(this IQueryable<Lead> query, string? followUp) =>
        !string.IsNullOrWhiteSpace(followUp) && followUp != "none"
            ? query.OrderBy(l => l.NextFollowUpDate).ThenByDescending(l => l.CreatedAt).ThenBy(l => l.Id)
            : query.OrderByDescending(l => l.CreatedAt).ThenBy(l => l.Id);

    /// <summary>The list's figures: all, open, follow-ups due today, overdue follow-ups, open Leads never contacted.</summary>
    public static async Task<LeadsSummaryDto> SummaryAsync(IQueryable<Lead> leads, DbContext db, DateOnly today, CancellationToken ct) =>
        new(
            await leads.CountAsync(ct),
            await leads.WhereOpen(db).CountAsync(ct),
            await leads.CountAsync(l => l.NextFollowUpDate == today, ct),
            await leads.CountAsync(l => l.NextFollowUpDate != null && l.NextFollowUpDate < today, ct),
            await leads.WhereOpen(db).CountAsync(l => l.LastContactOutcome == null, ct));
}
