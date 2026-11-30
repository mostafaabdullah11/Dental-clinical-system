using System.Text;
using System.Text.Json;
using Clinic.PatientImport;

// Clinic legacy patient import (Owner decision 2026-11-29). Console output is counts only — never a patient name or phone.
//   analyse <workbook.xlsx> [--out <private dir>]       read the old daily sheets locally; write the private manifest / review / history
//   import <manifest.json> --api <https://host> --user <manager> --password-file <file> [--per-minute 250] [--dry-run]
//          [--insecure-localhost]                         register the manifest's patients (idempotent; safe to run again)
Console.OutputEncoding = Encoding.UTF8;
try
{
    return args.FirstOrDefault() switch
    {
        "analyse" or "analyze" when args.Length >= 2 => Analyse(args[1], Option(args, "--out")),
        "import" when args.Length >= 2 => await ImportAsync(args[1], args),
        _ => Usage(),
    };
}
catch (Exception e) when (e is InvalidOperationException or InvalidDataException or IOException or UnauthorizedAccessException or JsonException
                              or HttpRequestException)
{
    Console.Error.WriteLine(e.Message);
    return 2;
}

static int Usage()
{
    Console.Error.WriteLine("usage: Clinic.PatientImport analyse <workbook.xlsx> [--out <dir>]");
    Console.Error.WriteLine("       Clinic.PatientImport import <manifest.json> --api <url> --user <manager> --password-file <file> [--per-minute 250] [--dry-run] [--insecure-localhost]");
    return 2;
}

static string? Option(string[] args, string name)
{
    var i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}

static int Analyse(string workbook, string? output)
{
    var outputDir = output ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(workbook))!, "import-output");
    Outputs.EnsurePrivate(outputDir); // before reading anything
    var sha = Outputs.Sha256(workbook);
    var read = DailySheets.Read(XlsxReader.Read(workbook));
    var plan = Planner.Plan(read.Rows);
    Outputs.Write(outputDir, plan, read, workbook, sha);
    Console.Write(Outputs.Summary(plan, read, sha));
    Console.WriteLine($"private outputs: {outputDir}");
    return 0;
}

static async Task<int> ImportAsync(string manifestPath, string[] args)
{
    var manifest = Outputs.ReadManifest(manifestPath);
    var api = Option(args, "--api") ?? throw new InvalidOperationException("--api is required.");
    var user = Option(args, "--user") ?? throw new InvalidOperationException("--user is required.");
    var passwordFile = Option(args, "--password-file") ?? throw new InvalidOperationException("--password-file is required.");
    var perMinute = int.TryParse(Option(args, "--per-minute"), out var n) ? n : 250;
    var baseUri = new Uri(api);
    var insecure = args.Contains("--insecure-localhost");
    if (insecure && !baseUri.IsLoopback)
    {
        throw new InvalidOperationException("--insecure-localhost is accepted only for a local API (localhost).");
    }

    using var handler = new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false };
    if (insecure)
    {
        handler.ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator;
    }

    using var http = new HttpClient(handler) { BaseAddress = baseUri, Timeout = TimeSpan.FromSeconds(60) };
    var importer = new ApiImporter(http, Console.WriteLine);
    await importer.LoginAsync(user, (await File.ReadAllLinesAsync(passwordFile)).FirstOrDefault() ?? string.Empty, CancellationToken.None);
    Console.WriteLine($"manifest: {manifest.Patients.Count} patients (source sha256 {manifest.SourceSha256[..12]}…); signed in to {baseUri.Host}");
    if (args.Contains("--dry-run"))
    {
        Console.WriteLine("dry run: nothing sent.");
        return 0;
    }

    var report = await importer.ImportAsync(manifest, perMinute, CancellationToken.None);
    var reportPath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(manifestPath))!, $"import-result-{DateTime.UtcNow:yyyyMMddTHHmmssZ}.json");
    Outputs.EnsurePrivate(Path.GetDirectoryName(reportPath)!);
    await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(report, Outputs.Json));
    Console.WriteLine($"patients {report.Patients}: created {report.Created}, already imported {report.AlreadyImported}, failed {report.Failed}");
    foreach (var failure in report.Outcomes.Where(o => o.Status == "failed").GroupBy(o => $"{o.HttpStatus} {o.Code}"))
    {
        Console.WriteLine($"  failed {failure.Key}: {failure.Count()}");
    }

    Console.WriteLine($"result: {reportPath}");
    return report.Failed == 0 ? 0 : 1;
}
