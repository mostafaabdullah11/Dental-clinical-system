using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Clinic.PatientImport;

/// <summary>The approved import, re-runnable without the workbook: who to register and under which stable key. PRIVATE.</summary>
internal sealed record Manifest(string Format, string SourceFile, string SourceSha256, string GeneratedAtUtc, int SourceRows,
    IReadOnlyList<ManifestPatient> Patients)
{
    public const string CurrentFormat = "clinic-legacy-patient-import/1";
}

internal sealed record ManifestPatient(Guid Key, string FullName, string? Phone, string Basis, IReadOnlyList<string> Rows);

/// <summary>
/// Writes the analysis. Everything except summary.txt holds patient data, so the output directory must be outside any git working tree
/// (checked) — by default next to the workbook. summary.txt holds counts only.
/// </summary>
internal static class Outputs
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // Arabic stays readable in the private files
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public static void EnsurePrivate(string directory)
    {
        for (var dir = new DirectoryInfo(Path.GetFullPath(directory)); dir is not null; dir = dir.Parent)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, ".git")) || File.Exists(Path.Combine(dir.FullName, ".git")))
            {
                throw new InvalidOperationException(
                    $"Refused: {directory} is inside a git working tree ({dir.FullName}). Patient data must stay outside every repository.");
            }
        }
    }

    public static string Sha256(string file)
    {
        using var stream = File.OpenRead(file);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    public static Manifest ToManifest(ImportPlan plan, string sourceFile, string sha256) => new(Manifest.CurrentFormat, Path.GetFileName(sourceFile),
        sha256, DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture), plan.SourceRows,
        plan.Candidates.Select(c => new ManifestPatient(c.Key, c.FullName, c.Phone, c.Basis, c.Rows.Select(r => r.ToString()).ToList())).ToList());

    public static string Summary(ImportPlan plan, DailySheets.Result read, string sha256)
    {
        var reviewRows = plan.Review.Sum(r => r.Rows.Count);
        var builder = new StringBuilder();
        builder.AppendLine("Clinic legacy patient import — analysis summary (counts only, no patient data)");
        builder.AppendLine(CultureInfo.InvariantCulture, $"source sha256:            {sha256}");
        builder.AppendLine(CultureInfo.InvariantCulture, $"sheets:                   {read.Sheets} (without a patient table: {read.SheetsWithoutHeader.Count})");
        builder.AppendLine(CultureInfo.InvariantCulture, $"source rows:              {plan.SourceRows}");
        builder.AppendLine(CultureInfo.InvariantCulture, $"patients to import:       {plan.Candidates.Count}");
        foreach (var basis in plan.Candidates.GroupBy(c => c.Basis).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            builder.AppendLine(CultureInfo.InvariantCulture, $"  {basis.Key,-24}{basis.Count()} patients from {basis.Sum(c => c.Rows.Count)} rows");
        }

        builder.AppendLine(CultureInfo.InvariantCulture, $"  repeat rows merged:     {plan.Candidates.Sum(c => c.Rows.Count) - plan.Candidates.Count}");
        builder.AppendLine(CultureInfo.InvariantCulture, $"held for review:          {plan.Review.Count} groups, {reviewRows} rows");
        foreach (var reason in plan.Review.GroupBy(r => r.Reason).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            builder.AppendLine(CultureInfo.InvariantCulture, $"  {reason.Key,-36}{reason.Count()} groups, {reason.Sum(r => r.Rows.Count)} rows");
        }

        builder.AppendLine(CultureInfo.InvariantCulture, $"rejected (no name):       {plan.Rejected.Count} rows");
        var accounted = plan.Candidates.Sum(c => c.Rows.Count) + reviewRows + plan.Rejected.Sum(r => r.Rows.Count);
        builder.AppendLine(CultureInfo.InvariantCulture, $"reconciliation:           {plan.SourceRows} source rows = {plan.Candidates.Sum(c => c.Rows.Count)} imported rows + {reviewRows} review rows + {plan.Rejected.Count} rejected rows ({(accounted == plan.SourceRows ? "OK" : "MISMATCH")})");
        return builder.ToString();
    }

    public static void Write(string directory, ImportPlan plan, DailySheets.Result read, string sourceFile, string sha256)
    {
        EnsurePrivate(directory);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "summary.txt"), Summary(plan, read, sha256), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(directory, "manifest.json"), JsonSerializer.Serialize(ToManifest(plan, sourceFile, sha256), Json), new UTF8Encoding(false));
        WriteCsv(Path.Combine(directory, "review.csv"), ["reason", "names", "phones", "rows", "row_count", "decision"],
            plan.Review.Select(r => new[] { r.Reason, string.Join(" | ", r.Names), string.Join(" | ", r.Phones), string.Join(" ", r.Rows), r.Rows.Count.ToString(CultureInfo.InvariantCulture), string.Empty }));
        WriteCsv(Path.Combine(directory, "rejected.csv"), ["reason", "phone", "row"],
            plan.Rejected.Select(r => new[] { r.Reason, string.Join(" | ", r.Phones), string.Join(" ", r.Rows) }));

        var status = new Dictionary<SourceRef, string>();
        foreach (var c in plan.Candidates)
        {
            c.Rows.ToList().ForEach(r => status[r] = "import:" + c.Key);
        }

        foreach (var r in plan.Review)
        {
            r.Rows.ToList().ForEach(x => status[x] = "review:" + r.Reason);
        }

        foreach (var r in plan.Rejected)
        {
            r.Rows.ToList().ForEach(x => status[x] = "rejected:" + r.Reason);
        }

        WriteCsv(Path.Combine(directory, "history.csv"),
            ["sheet", "row", "sheet_date", "status", "name", "phone", "procedure", "doctor", "exam_fee", "cash", "instapay_card", "remaining", "cost", "sales"],
            read.Rows.Select(s => new[]
            {
                s.Ref.Sheet, s.Ref.Row.ToString(CultureInfo.InvariantCulture), s.SheetDate ?? string.Empty, status.GetValueOrDefault(s.Ref, string.Empty),
                s.Name ?? string.Empty, s.Phone ?? string.Empty, s.Procedure ?? string.Empty, s.Doctor ?? string.Empty, s.ExamFee ?? string.Empty,
                s.Cash ?? string.Empty, s.Card ?? string.Empty, s.Remaining ?? string.Empty, s.Cost ?? string.Empty, s.SalesEmployee ?? string.Empty,
            }));
    }

    /// <summary>UTF-8 with a byte-order mark so Excel shows Arabic correctly; RFC 4180 quoting.</summary>
    private static void WriteCsv(string path, string[] header, IEnumerable<string[]> rows)
    {
        using var writer = new StreamWriter(path, false, new UTF8Encoding(true));
        writer.WriteLine(string.Join(',', header.Select(Quote)));
        foreach (var row in rows)
        {
            writer.WriteLine(string.Join(',', row.Select(Quote)));
        }
    }

    private static string Quote(string value) =>
        value.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;

    public static Manifest ReadManifest(string path) =>
        JsonSerializer.Deserialize<Manifest>(File.ReadAllText(path), Json) is { Format: Manifest.CurrentFormat } m
            ? m : throw new InvalidDataException($"{path} is not a {Manifest.CurrentFormat} manifest.");
}
