namespace Clinic.DemoSeed;

/// <summary>The programmatic entry point of the demo seed (used by the automated tests; the CLI is <see cref="SeedEntry"/>).</summary>
public static class DemoSeeder
{
    public const string DefaultPassword = SeedEntry.DefaultPassword;

    public const string ManagerUserName = SeedEntry.ManagerUserName;

    /// <summary>Owner decision 2026-11-21: the dedicated Manager demo login created by <c>today</c>.</summary>
    public const string ManagerDemoUserName = DayStories.ManagerDemoUserName;

    /// <summary>
    /// Plays the demo history into the database behind <paramref name="connectionString"/> (the clinic_app role).
    /// 0 = done or already present; 2 = refused (guard) or failed. The guard is evaluated here too, so no caller can skip it.
    /// </summary>
    public static async Task<int> RunAsync(string connectionString, string password = DefaultPassword, bool allowExistingData = false)
    {
        var refusal = DemoGuard.CheckCurrent(connectionString, requireThrowawayName: false);
        if (refusal is not null)
        {
            Console.Error.WriteLine(refusal);
            return 2;
        }

        try
        {
            return await SeedEntry.SeedAsync(connectionString, password, allowExistingData, resetManager: false);
        }
        catch (SeedException e)
        {
            Console.Error.WriteLine(e.Message);
            return 2;
        }
    }

    /// <summary>
    /// Owner decision 2026-11-21: the day pack of the clinic date of <paramref name="anchor"/> (default: now) plus the manager.demo account;
    /// idempotent per date. Same exit codes.
    /// </summary>
    public static async Task<int> RunTodayAsync(string connectionString, string password = DefaultPassword, DateTimeOffset? anchor = null)
    {
        var refusal = DemoGuard.CheckCurrent(connectionString, requireThrowawayName: false);
        if (refusal is not null)
        {
            Console.Error.WriteLine(refusal);
            return 2;
        }

        try
        {
            return await DayStories.RunTodayAsync(connectionString, password, anchor);
        }
        catch (SeedException e)
        {
            Console.Error.WriteLine(e.Message);
            return 2;
        }
    }

    /// <summary>
    /// Owner decisions 2026-11-27: Leads over two months and the lab / implant sheet cases (Crown / Abutment / Screw) of several Doctors, at
    /// past moments, on a finished demo (idempotent). Same exit codes.
    /// </summary>
    public static async Task<int> RunSheetsAndLeadsAsync(string connectionString, string password = DefaultPassword)
    {
        var refusal = DemoGuard.CheckCurrent(connectionString, requireThrowawayName: false);
        if (refusal is not null)
        {
            Console.Error.WriteLine(refusal);
            return 2;
        }

        try
        {
            return await DayStories.RunSheetsAndLeadsAsync(connectionString, password);
        }
        catch (SeedException e)
        {
            Console.Error.WriteLine(e.Message);
            return 2;
        }
    }

    /// <summary>Adds the fixed clinic days 12–15 November 2026 to a finished demo (<see cref="DayStories"/>; idempotent). Same exit codes.</summary>
    public static async Task<int> RunDaysAsync(string connectionString, string password = DefaultPassword)
    {
        var refusal = DemoGuard.CheckCurrent(connectionString, requireThrowawayName: false);
        if (refusal is not null)
        {
            Console.Error.WriteLine(refusal);
            return 2;
        }

        try
        {
            return await DayStories.RunAsync(connectionString, password);
        }
        catch (SeedException e)
        {
            Console.Error.WriteLine(e.Message);
            return 2;
        }
    }
}
