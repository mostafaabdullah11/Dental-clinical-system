using System.Text.Json;

namespace Clinic.DemoSeed;

internal sealed record StaffRef(Guid StaffId, Guid UserId, string UserName, string FullName);

internal sealed record PatientRef(Guid Id, string Code, string Name, int Index);

/// <summary>
/// The shared state of one seeding run: sessions, the staff that was created and the patients registered so far. Without a host the
/// world can only be used to build and validate the script (<see cref="DemoScript"/>); every API call needs the host.
/// </summary>
internal sealed class World(SeedHost? host, SeedClock clock, ClinicTime time, string password, string managerUserName)
{
    private readonly Dictionary<string, ApiSession> sessions = new(StringComparer.Ordinal);
    private PublicClient? publicClient;

    public PublicClient Public => publicClient ??= new(Host);

    private SeedHost Host => host ?? throw new InvalidOperationException("This demo world only builds the script; it has no API host.");

    public SeedClock Clock => clock;
    public ClinicTime Time => time;
    public string Password => password;

    public ApiSession Manager => As(managerUserName);

    /// <summary>The demo Moderator (Owner decision 2026-11-03): registers the new Leads and patients and assigns each to a Sales employee.</summary>
    public ApiSession Moderator => As(Foundation.ModeratorUserName);

    public ApiSession As(string userName)
    {
        if (!sessions.TryGetValue(userName, out var session))
        {
            session = new ApiSession(Host, clock, userName, password);
            sessions[userName] = session;
        }

        return session;
    }

    public ApiSession As(StaffRef staff) => As(staff.UserName);

    /// <summary>Doctors by short key (surgeon, ortho, demo, gp2 … gp6).</summary>
    public Dictionary<string, StaffRef> Doctors { get; } = new(StringComparer.Ordinal);

    /// <summary>Sales / Reception by short key (demo, two, three).</summary>
    public Dictionary<string, StaffRef> Sales { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, Guid> Assistants { get; } = new(StringComparer.Ordinal);

    public Dictionary<int, PatientRef> Patients { get; } = [];

    public Dictionary<string, string> PaymentMethodCodes { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, Guid> ExpenseCategories { get; } = new(StringComparer.Ordinal);

    /// <summary>Loose, story-owned facts (ids of cases, charges, payments) that later steps need.</summary>
    public Dictionary<string, Guid> Facts { get; } = new(StringComparer.Ordinal);

    private readonly Dictionary<int, DateTimeOffset> neededPatients = [];

    /// <summary>A story needs this patient to exist by <paramref name="by"/>; the earliest request wins and the patient is registered once.</summary>
    public void NeedPatient(int index, DateTimeOffset by) =>
        neededPatients[index] = neededPatients.TryGetValue(index, out var existing) && existing < by ? existing : by;

    public const string PatientKeyPrefix = "patient:";

    /// <summary>The plan reference of a scripted patient (provided by its registration step, required by every step that uses it).</summary>
    public static string PatientKey(int index) => PatientKeyPrefix + index;

    /// <summary>A treatment case of <paramref name="procedureCode"/> exists for the patient (provided by the encounter's Treat step).</summary>
    public static string CaseKey(int patient, string procedureCode) => $"case:{procedureCode}:{patient}";

    /// <summary>The patient has a charge (provided by a Visit finalization).</summary>
    public static string ChargeKey(int patient) => $"charge:{patient}";

    /// <summary>The patient has a recorded payment.</summary>
    public static string PaymentKey(int patient) => $"payment:{patient}";

    /// <summary>
    /// A step that uses scripted patients: each patient is requested in time (registered at least 30 minutes earlier) and the step
    /// declares the reference, so the plan's validation proves the ordering before anything runs.
    /// </summary>
    public void PatientStep(Plan plan, DateTimeOffset at, string label, Func<Task> run, params int[] patients) =>
        ScenarioStep(plan, at, label, run, patients);

    /// <summary>
    /// A step that uses scripted patients and facts other steps create (<paramref name="requires"/>) and creates facts of its own
    /// (<paramref name="provides"/>); the plan validation proves every such dependency runs first.
    /// </summary>
    public void ScenarioStep(Plan plan, DateTimeOffset at, string label, Func<Task> run, int[] patients, string[]? requires = null, string[]? provides = null)
    {
        foreach (var patient in patients)
        {
            NeedPatient(patient, at.AddMinutes(-30));
        }

        plan.At(at, label, run, [.. patients.Select(PatientKey), .. requires ?? []], provides);
    }

    public IReadOnlyDictionary<int, DateTimeOffset> NeededPatients => neededPatients;

    public Dictionary<string, int> Stats { get; } = new(StringComparer.Ordinal);

    public void Bump(string key, int by = 1) => Stats[key] = Stats.GetValueOrDefault(key) + by;

    public Random Rng { get; } = new(20261028);

    public StaffRef Doctor(string key) => Doctors[key];

    public StaffRef SalesStaff(string key) => Sales[key];

    public ApiSession SalesSession(string key) => As(Sales[key]);

    public ApiSession DoctorSession(string key) => As(Doctors[key]);

    public T Pick<T>(IReadOnlyList<T> items) => items[Rng.Next(items.Count)];

    public static string NormalizeMoney(decimal value) => Json.Money(value);

    public static JsonElement None => default;
}
