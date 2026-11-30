using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Clinic.PatientImport;

internal sealed record ImportOutcome(Guid Key, string Status, int HttpStatus, string? Code, Guid? PatientId, string? PatientCode);

internal sealed record ImportReport(string StartedAtUtc, string FinishedAtUtc, string Api, string SourceSha256, int Patients, int Created,
    int AlreadyImported, int Failed, IReadOnlyList<ImportOutcome> Outcomes);

/// <summary>
/// Registers the manifest's patients through the real API as a Manager — POST /api/manager/patients/legacy-import with the patient's
/// stable key as Idempotency-Key, so a repeated run answers 200 with the same patient and registers nobody new. Signs in like the web
/// app (CSRF token + cookies, handled here so any HttpClient works), stays under the per-user request limit and waits on 429.
/// </summary>
internal sealed class ApiImporter(HttpClient http, Action<string> log)
{
    private const string ImportPath = "/api/manager/patients/legacy-import";
    private readonly Dictionary<string, string> cookies = new(StringComparer.Ordinal);
    private string? csrf;

    public async Task LoginAsync(string userName, string password, CancellationToken ct)
    {
        await RefreshCsrfAsync(ct);
        using var response = await SendAsync(HttpMethod.Post, "/api/auth/login", new { userName, password }, null, ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Sign-in refused ({(int)response.StatusCode}).");
        }

        await RefreshCsrfAsync(ct);
    }

    public async Task<ImportReport> ImportAsync(Manifest manifest, int perMinute, CancellationToken ct)
    {
        var started = DateTime.UtcNow;
        var outcomes = new List<ImportOutcome>();
        var interval = TimeSpan.FromMilliseconds(60_000.0 / Math.Max(1, perMinute));
        var clock = Stopwatch.StartNew();
        var sent = 0;
        foreach (var patient in manifest.Patients)
        {
            var due = interval * sent;
            if (clock.Elapsed < due)
            {
                await Task.Delay(due - clock.Elapsed, ct);
            }

            sent++;
            outcomes.Add(await ImportOneAsync(patient, ct));
            if (outcomes.Count % 250 == 0)
            {
                log($"  {outcomes.Count} / {manifest.Patients.Count} sent");
            }
        }

        return new ImportReport(started.ToString("O"), DateTime.UtcNow.ToString("O"), http.BaseAddress?.ToString() ?? string.Empty,
            manifest.SourceSha256, manifest.Patients.Count, outcomes.Count(o => o.Status == "created"),
            outcomes.Count(o => o.Status == "already-imported"), outcomes.Count(o => o.Status == "failed"), outcomes);
    }

    private async Task<ImportOutcome> ImportOneAsync(ManifestPatient patient, CancellationToken ct)
    {
        var body = new
        {
            fullName = patient.FullName, dateOfBirth = (string?)null, ageYearsRecorded = (int?)null, phone = patient.Phone,
            whatsapp = (string?)null, email = (string?)null, address = (string?)null, crmNotes = (string?)null,
        };
        for (var attempt = 1; ; attempt++)
        {
            HttpResponseMessage response;
            try
            {
                response = await SendAsync(HttpMethod.Post, ImportPath, body, patient.Key, ct);
            }
            catch (HttpRequestException) when (attempt < 4)
            {
                await Task.Delay(TimeSpan.FromSeconds(5 * attempt), ct);
                continue;
            }

            using (response)
            {
                var status = (int)response.StatusCode;
                if (response.StatusCode == HttpStatusCode.TooManyRequests && attempt < 6)
                {
                    var wait = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(60);
                    log($"  rate limit reached — waiting {wait.TotalSeconds:0} s");
                    await Task.Delay(wait, ct);
                    continue;
                }

                if (status >= 500 && attempt < 4)
                {
                    await Task.Delay(TimeSpan.FromSeconds(5 * attempt), ct);
                    continue;
                }

                using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
                if (status is 200 or 201 && json.RootElement.TryGetProperty("patient", out var p))
                {
                    return new ImportOutcome(patient.Key, status == 201 ? "created" : "already-imported", status, null,
                        p.GetProperty("id").GetGuid(), p.GetProperty("patientCode").GetString());
                }

                var code = json.RootElement.TryGetProperty("code", out var c) ? c.GetString() : null;
                return new ImportOutcome(patient.Key, "failed", status, code, null, null);
            }
        }
    }

    private async Task RefreshCsrfAsync(CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Get, "/api/auth/csrf", null, null, ct);
        response.EnsureSuccessStatusCode();
        csrf = (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("token").GetString();
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body, Guid? key, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Accept.ParseAdd("application/json");
        if (cookies.Count > 0)
        {
            request.Headers.TryAddWithoutValidation("Cookie", string.Join("; ", cookies.Select(c => $"{c.Key}={c.Value}")));
        }

        if (method != HttpMethod.Get && csrf is not null)
        {
            request.Headers.TryAddWithoutValidation("X-CSRF-TOKEN", csrf);
        }

        if (key is not null)
        {
            request.Headers.TryAddWithoutValidation("Idempotency-Key", key.Value.ToString());
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        var response = await http.SendAsync(request, ct);
        if (response.Headers.TryGetValues("Set-Cookie", out var setCookies))
        {
            foreach (var header in setCookies)
            {
                var pair = header.Split(';', 2)[0];
                var eq = pair.IndexOf('=', StringComparison.Ordinal);
                if (eq <= 0)
                {
                    continue;
                }

                var (name, value) = (pair[..eq].Trim(), pair[(eq + 1)..].Trim());
                if (value.Length == 0 || header.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase))
                {
                    cookies.Remove(name);
                }
                else
                {
                    cookies[name] = value;
                }
            }
        }

        return response;
    }
}
