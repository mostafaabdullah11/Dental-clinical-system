namespace Clinic.DemoSeed;

/// <summary>One scripted step as the plan will run it (for tests and diagnostics).</summary>
public sealed record DemoScriptStep(DateTimeOffset When, string Label, IReadOnlyCollection<string> Requires, IReadOnlyCollection<string> Provides);

/// <summary>The complete script for a given "today": its steps in run order and every broken reference (empty = valid).</summary>
public sealed record DemoScriptInspection(int StepCount, IReadOnlyList<string> Problems, IReadOnlyList<DemoScriptStep> Steps);

/// <summary>
/// Builds the demo script exactly as <c>seed</c> / <c>reset</c> play it (the same registration code), without an API host, so its
/// references can be validated for any day the tool might be run on.
/// </summary>
public static class DemoScript
{
    internal static void Register(Plan plan, World world)
    {
        Foundation.Register(plan, world);
        Stories.Register(plan, world);
    }

    public static DemoScriptInspection Inspect(DateTimeOffset realNow)
    {
        var clock = new SeedClock();
        var time = new ClinicTime(TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo"), realNow);
        var world = new World(null, clock, time, DemoSeeder.DefaultPassword, SeedEntry.ManagerUserName);
        var plan = new Plan(clock);
        Register(plan, world);
        return new DemoScriptInspection(plan.Count, plan.Validate(),
            plan.Ordered.Select(s => new DemoScriptStep(s.When, s.Label, s.Requires, s.Provides)).ToList());
    }
}
