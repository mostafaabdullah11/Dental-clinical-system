namespace Clinic.SharedKernel.Security;

/// <summary>
/// The only application roles (FR-AUTH-001). Assistant is a staff type, never a role. MODERATOR (Owner decision 2026-11-03) only
/// registers new Leads / direct Patients and assigns each to a Sales / Reception employee; it has no other operational access.
/// </summary>
public static class Roles
{
    public const string Manager = "MANAGER";
    public const string Doctor = "DOCTOR";
    public const string SalesReception = "SALES_RECEPTION";
    public const string Moderator = "MODERATOR";

    public static readonly IReadOnlyList<string> All = [Manager, Doctor, SalesReception, Moderator];

    public static bool IsValid(string? role) => role is not null && All.Contains(role);
}
