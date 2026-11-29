namespace Clinic.DemoSeed;

/// <summary>
/// The chronological script. Stories register timestamped steps; the plan sorts them (stable) and plays them in order,
/// moving the seed clock to each step first. A step may use only what earlier steps created: a step that uses a scripted entity
/// declares it (<c>requires</c>) and the step that creates it declares it too (<c>provides</c>), so the whole ordered script is
/// validated before the first call is made.
/// </summary>
internal sealed class Plan(SeedClock clock)
{
    private readonly List<Step> steps = [];

    public int Count => steps.Count;

    public void At(DateTimeOffset when, string label, Func<Task> run, IReadOnlyCollection<string>? requires = null, IReadOnlyCollection<string>? provides = null) =>
        steps.Add(new Step(when, steps.Count, label, run, requires ?? [], provides ?? []));

    /// <summary>The steps in the order they will run (time, then registration order).</summary>
    public IReadOnlyList<(DateTimeOffset When, string Label, IReadOnlyCollection<string> Requires, IReadOnlyCollection<string> Provides)> Ordered =>
        Order().Select(s => (s.When, s.Label, s.Requires, s.Provides)).ToList();

    /// <summary>
    /// Every reference a step declares must be provided by an earlier step. Returns one message per broken reference, e.g.
    /// <c>appointment step 'book 20' references missing patient/scenario key 20 …</c>.
    /// </summary>
    public IReadOnlyList<string> Validate()
    {
        var provided = new Dictionary<string, (DateTimeOffset When, string Label)>(StringComparer.Ordinal);
        var problems = new List<string>();
        foreach (var step in Order())
        {
            foreach (var key in step.Requires.Where(k => !provided.ContainsKey(k)))
            {
                var kind = step.Label.StartsWith("book ", StringComparison.Ordinal) ? "appointment step" : "step";
                var later = Order().FirstOrDefault(s => s.Provides.Contains(key));
                problems.Add($"{kind} '{step.Label}' at {step.When:yyyy-MM-dd HH:mm}Z references missing patient/scenario key {Describe(key)}"
                             + (later is null ? " (no step creates it)" : $" (created only later by '{later.Label}' at {later.When:yyyy-MM-dd HH:mm}Z)"));
            }

            foreach (var created in step.Provides)
            {
                provided.TryAdd(created, (step.When, step.Label));
            }
        }

        return problems;
    }

    public async Task RunAsync(Action<string> log)
    {
        var problems = Validate();
        if (problems.Count > 0)
        {
            throw new SeedException($"Demo script validation failed: {problems[0]}"
                                    + (problems.Count > 1 ? $" (+{problems.Count - 1} more: {string.Join("; ", problems.Skip(1).Take(5))})" : ""));
        }

        var ordered = Order();
        if (ordered.Count == 0)
        {
            return;
        }

        clock.Start(ordered[0].When);
        var done = 0;
        foreach (var step in ordered)
        {
            clock.Set(step.When);
            try
            {
                await step.Run();
            }
            catch (Exception e) when (e is SeedException or InvalidOperationException or KeyNotFoundException or ArgumentException or FormatException)
            {
                throw new SeedException($"Step '{step.Label}' at {step.When:yyyy-MM-dd HH:mm}Z failed: {e.GetType().Name}: {e.Message}");
            }

            done++;
            if (done % 50 == 0)
            {
                log($"  … {done}/{ordered.Count} steps");
            }
        }

        log($"  … {done}/{ordered.Count} steps");
    }

    private List<Step> Order() => steps.OrderBy(s => s.When).ThenBy(s => s.Order).ToList();

    private static string Describe(string key) => key.StartsWith(World.PatientKeyPrefix, StringComparison.Ordinal) ? key[World.PatientKeyPrefix.Length..] : key;

    private sealed record Step(DateTimeOffset When, int Order, string Label, Func<Task> Run, IReadOnlyCollection<string> Requires, IReadOnlyCollection<string> Provides);
}
