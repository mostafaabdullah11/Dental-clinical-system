using System.Globalization;
using System.Text.RegularExpressions;

namespace Clinic.PatientImport;

/// <summary>A worksheet row reference, e.g. sheet «السبت 1 نوفمبر», Excel row 12.</summary>
internal sealed record SourceRef(string Sheet, int Row)
{
    public override string ToString() => $"{Sheet}!{Row}";
}

/// <summary>
/// One row of a daily sheet's patient table, values exactly as in the workbook (text). Name / Phone feed the patient identity; the other
/// columns are the visit's historical record, kept only in the private history output — never turned into appointments or money.
/// </summary>
internal sealed record SourceRow(
    SourceRef Ref, string? SheetDate, string? Name, string? Phone, string? Procedure, string? Doctor, string? ExamFee, string? Cash,
    string? Card, string? Remaining, string? Cost, string? SalesEmployee);

/// <summary>
/// Reads the clinic's daily-sheet workbook: one sheet per day, a header row with «الاسم» and «NUMBER», the patient table under it.
/// Columns are found by their header labels, so a sheet with an extra or moved column still reads correctly.
/// </summary>
internal static partial class DailySheets
{
    public sealed record Result(IReadOnlyList<SourceRow> Rows, int Sheets, IReadOnlyList<string> SheetsWithoutHeader);

    private enum Field { Name, Phone, Procedure, Doctor, ExamFee, Cash, Card, Remaining, Cost, Sales }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    internal static string Text(object? value) => value switch
    {
        null => string.Empty,
        string s => Spaces().Replace(s, " ").Trim(),
        double d when Math.Abs(d % 1) < 1e-9 && Math.Abs(d) < 1e15 => ((long)d).ToString(CultureInfo.InvariantCulture),
        double d => d.ToString("0.############", CultureInfo.InvariantCulture),
        DateTime t => t.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        bool b => b ? "TRUE" : "FALSE",
        _ => Spaces().Replace(value.ToString() ?? string.Empty, " ").Trim(),
    };

    private static Field? Classify(string label) => label switch
    {
        "الاسم" => Field.Name,
        "NUMBER" => Field.Phone,
        "الإجراء" or "الاجراء" => Field.Procedure,
        "DR" => Field.Doctor,
        "الكشف" => Field.ExamFee,
        "CASH" => Field.Cash,
        "الباقي" => Field.Remaining,
        "Cost" => Field.Cost,
        "السيلز" => Field.Sales,
        _ when label.StartsWith("INSTA", StringComparison.OrdinalIgnoreCase) || label.StartsWith("Instapay", StringComparison.OrdinalIgnoreCase) => Field.Card,
        _ => null,
    };

    public static Result Read(IReadOnlyList<XlsxSheet> sheets)
    {
        var rows = new List<SourceRow>();
        var withoutHeader = new List<string>();
        foreach (var sheet in sheets)
        {
            var headerIndex = -1;
            for (var i = 0; i < sheet.Rows.Count; i++)
            {
                var texts = sheet.Rows[i].Cells.Values.Select(Text).ToHashSet(StringComparer.Ordinal);
                if (texts.Contains("الاسم") && texts.Contains("NUMBER"))
                {
                    headerIndex = i;
                    break;
                }
            }

            if (headerIndex < 0)
            {
                withoutHeader.Add(sheet.Name);
                continue;
            }

            var columns = new Dictionary<Field, int>();
            foreach (var (column, value) in sheet.Rows[headerIndex].Cells)
            {
                if (Classify(Text(value)) is { } field && !columns.ContainsKey(field))
                {
                    columns[field] = column;
                }
            }

            var sheetDate = SheetDate(sheet, headerIndex);
            var labels = sheet.Rows[headerIndex].Cells.Values.Select(Text).ToHashSet(StringComparer.Ordinal);
            for (var i = headerIndex + 1; i < sheet.Rows.Count; i++)
            {
                var (rowNumber, cells) = sheet.Rows[i];
                string? Get(Field f) => columns.TryGetValue(f, out var c) && cells.TryGetValue(c, out var v) && Text(v) is { Length: > 0 } t ? t : null;
                var name = Get(Field.Name);
                if (name is not null && labels.Contains(name))
                {
                    continue; // a repeated header row
                }

                var row = new SourceRow(new SourceRef(sheet.Name, rowNumber), sheetDate, name, Get(Field.Phone), Get(Field.Procedure),
                    Get(Field.Doctor), Get(Field.ExamFee), Get(Field.Cash), Get(Field.Card), Get(Field.Remaining), Get(Field.Cost), Get(Field.Sales));
                if (row.Name is null && row.Phone is null && row.Procedure is null && row.Cash is null && row.Card is null && row.ExamFee is null)
                {
                    continue; // an empty line of the table (other columns of the sheet, e.g. its expenses block, are not patients)
                }

                rows.Add(row);
            }
        }

        return new Result(rows, sheets.Count, withoutHeader);
    }

    /// <summary>The date written above the table next to «التاريخ», or the first date above the header; null when none (kept as text).</summary>
    private static string? SheetDate(XlsxSheet sheet, int headerIndex)
    {
        string? first = null;
        for (var i = 0; i < headerIndex; i++)
        {
            var cells = sheet.Rows[i].Cells;
            var labelled = cells.Values.Any(v => Text(v) == "التاريخ");
            foreach (var value in cells.Values)
            {
                if (value is DateTime date)
                {
                    var text = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    if (labelled)
                    {
                        return text;
                    }

                    first ??= text;
                }
            }
        }

        return first;
    }
}
