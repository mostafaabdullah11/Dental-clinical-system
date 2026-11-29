namespace Clinic.Api.Composition;

/// <summary>
/// One OpenAPI document per audience (API A1): the Doctor document can contain no contact property and the
/// Sales document no clinical property, because each lists only its own audience's routes and DTOs. The Moderator document (Owner
/// decision 2026-11-03) holds only the intake routes.
/// </summary>
internal static class ApiDocuments
{
    public const string Doctor = "doctor";
    public const string Sales = "sales";
    public const string Manager = "manager";
    public const string Moderator = "moderator";
    public const string Auth = "auth";
    public const string Public = "public";

    public static void Add(IServiceCollection services)
    {
        foreach (var audience in new[] { Doctor, Sales, Manager, Moderator })
        {
            services.AddOpenApi(audience, o => o.ShouldInclude = d => d.GroupName == audience);
        }

        services.AddOpenApi(Auth, o => o.ShouldInclude = d =>
            d.GroupName is null && (d.RelativePath?.StartsWith("api/auth", StringComparison.Ordinal) == true
                                    || d.RelativePath?.StartsWith("api/me", StringComparison.Ordinal) == true));

        // The two anonymous feedback routes of the clinic website (Q-FDB-2).
        services.AddOpenApi(Public, o => o.ShouldInclude = d =>
            d.GroupName is null && d.RelativePath?.StartsWith("api/public", StringComparison.Ordinal) == true);
    }
}
