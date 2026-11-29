using System.Globalization;
using Clinic.DemoSeed;
using Xunit;

namespace Clinic.IntegrationTests.Demo;

/// <summary>
/// Regression for the "Step 'book 20' … KeyNotFoundException: The given key '20'" reset failure. The demo history is scaled to the
/// length of last month, so a patient that one story used was registered only because another story happened to need it earlier —
/// on some days it was not. Every scripted step now declares the patients it uses and the plan validates the whole ordered script
/// before the first call. These tests build the real script (no database) for every day of several months.
/// </summary>
public sealed class DemoScriptValidationTests
{
    private static readonly TimeZoneInfo Cairo = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");

    /// <summary>Every calendar day from 1 Sep 2026 to 31 Jan 2027 (several month turns, Fridays, the failing 1 Nov 2026), at 09:00 clinic time.</summary>
    public static TheoryData<string> Days()
    {
        var data = new TheoryData<string>();
        for (var day = new DateOnly(2026, 9, 1); day <= new DateOnly(2027, 1, 31); day = day.AddDays(1))
        {
            data.Add(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }

        return data;
    }

    private static DemoScriptInspection Inspect(string day)
    {
        var local = DateTime.ParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture).AddHours(9);
        return DemoScript.Inspect(new DateTimeOffset(local, Cairo.GetUtcOffset(local)).ToUniversalTime());
    }

    [Theory]
    [MemberData(nameof(Days))]
    public void Every_scripted_reference_is_created_before_it_is_used(string day)
    {
        var script = Inspect(day);
        Assert.True(script.StepCount > 1000, $"{day}: only {script.StepCount} steps");
        Assert.Empty(script.Problems);
    }

    [Theory]
    [MemberData(nameof(Days))]
    public void Every_book_step_references_a_patient_registered_earlier(string day)
    {
        var script = Inspect(day);
        var registered = new HashSet<string>(StringComparer.Ordinal);
        var books = 0;
        foreach (var step in script.Steps)
        {
            if (step.Label.StartsWith("book ", StringComparison.Ordinal))
            {
                books++;
                var key = "patient:" + step.Label["book ".Length..];
                Assert.True(step.Requires.Contains(key), $"{day}: '{step.Label}' does not declare {key}");
                Assert.True(registered.Contains(key), $"{day}: '{step.Label}' at {step.When:O} runs before {key} is registered");
            }

            registered.UnionWith(step.Provides);
        }

        Assert.True(books > 100, $"{day}: only {books} booking steps");
    }

    [Fact] // the exact failing case: on 2026-11-01 the board's cancelled booking of patient 20 five working days ago
    public void The_board_booking_of_patient_20_is_valid_on_1_November_2026()
    {
        var script = Inspect("2026-11-01");
        Assert.Empty(script.Problems);
        var steps = script.Steps.ToList();
        var books = steps.Select((s, i) => (s, i)).Where(x => x.s.Label == "book 20").ToList();
        Assert.NotEmpty(books);
        var registration = steps.FindIndex(s => s.Provides.Contains("patient:20"));
        Assert.True(registration >= 0, "patient 20 is never registered");
        Assert.All(books, b => Assert.True(registration < b.i, $"book 20 at {b.s.When:O} precedes the registration of patient 20"));
    }

    [Theory] // the second failure of 2026-11-01: the refund ran before the advance payment it refunds (both scaled to the same day)
    [MemberData(nameof(Days))]
    public void The_refund_of_advance_credit_always_follows_the_advance_payment(string day)
    {
        var steps = Inspect(day).Steps.ToList();
        var advance = steps.FindIndex(s => s.Label == "advance payment (no charge yet)");
        var refund = steps.FindIndex(s => s.Label == "refund of advance credit");
        Assert.True(advance >= 0 && refund > advance, $"{day}: advance #{advance}, refund #{refund}");
        Assert.Contains(World.PaymentKey(44), steps[refund].Requires);
    }

    [Fact] // the validation pass fails early, before any call, with the step and the missing key
    public async Task A_reference_to_a_patient_created_later_fails_validation_before_anything_runs()
    {
        var plan = new Plan(new SeedClock());
        var t = new DateTimeOffset(2026, 10, 25, 13, 0, 0, TimeSpan.Zero);
        var ran = false;
        plan.At(t, "book 20", () => { ran = true; return Task.CompletedTask; }, [World.PatientKey(20)]);
        plan.At(t.AddHours(1), "register patient 20", () => { ran = true; return Task.CompletedTask; }, provides: [World.PatientKey(20)]);

        Assert.Equal(
            "appointment step 'book 20' at 2026-10-25 13:00Z references missing patient/scenario key 20 (created only later by 'register patient 20' at 2026-10-25 14:00Z)",
            Assert.Single(plan.Validate()));
        var failure = await Assert.ThrowsAsync<SeedException>(() => plan.RunAsync(_ => { }));
        Assert.StartsWith("Demo script validation failed: appointment step 'book 20'", failure.Message, StringComparison.Ordinal);
        Assert.False(ran);
    }
}
