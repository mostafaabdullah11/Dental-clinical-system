using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace Clinic.PatientImport;

/// <summary>One worksheet: its name and its non-empty rows (1-based Excel row number → 0-based column → cached value).</summary>
internal sealed record XlsxSheet(string Name, IReadOnlyList<(int Row, IReadOnlyDictionary<int, object> Cells)> Rows);

/// <summary>
/// A minimal read-only .xlsx (Office Open XML) reader: worksheets in workbook order and their cached cell values — shared / inline
/// strings, numbers, booleans, and dates (numbers whose number format is a date format). Formulas are not evaluated (the cached value is
/// read, like Excel's "values only"). Base library only.
/// </summary>
internal static class XlsxReader
{
    private const string RelationshipNamespace = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XmlReaderSettings Settings = new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreWhitespace = false };
    private static readonly HashSet<int> BuiltInDateFormats = [14, 15, 16, 17, 18, 19, 20, 21, 22, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 45, 46, 47, 50, 51, 52, 53, 54, 55, 56, 57, 58];

    public static IReadOnlyList<XlsxSheet> Read(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var shared = ReadSharedStrings(zip);
        var dateStyles = ReadDateStyles(zip);
        var targets = ReadWorkbookRelationships(zip);
        var declared = new List<(string Name, string Target)>();
        using (var reader = Open(zip, "xl/workbook.xml") ?? throw new InvalidDataException("Not an .xlsx workbook (xl/workbook.xml missing)."))
        {
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "sheet"
                    && targets.TryGetValue(reader.GetAttribute("id", RelationshipNamespace) ?? string.Empty, out var target))
                {
                    declared.Add((reader.GetAttribute("name") ?? string.Empty, target));
                }
            }
        }

        return declared.Select(d => ReadSheet(zip, d.Name, d.Target, shared, dateStyles)).ToList();
    }

    private static XmlReader? Open(ZipArchive zip, string entry) =>
        zip.GetEntry(entry) is { } e ? XmlReader.Create(e.Open(), Settings) : null;

    private static Dictionary<string, string> ReadWorkbookRelationships(ZipArchive zip)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        using var reader = Open(zip, "xl/_rels/workbook.xml.rels");
        while (reader is not null && reader.Read())
        {
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "Relationship")
            {
                var target = reader.GetAttribute("Target") ?? string.Empty;
                map[reader.GetAttribute("Id") ?? string.Empty] = target.StartsWith('/') ? target.TrimStart('/') : "xl/" + target;
            }
        }

        return map;
    }

    private static List<string> ReadSharedStrings(ZipArchive zip)
    {
        var list = new List<string>();
        using var reader = Open(zip, "xl/sharedStrings.xml");
        if (reader is null)
        {
            return list;
        }

        StringBuilder? current = null;
        reader.MoveToContent();
        while (!reader.EOF)
        {
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "si")
            {
                if (reader.IsEmptyElement)
                {
                    list.Add(string.Empty);
                }
                else
                {
                    current = new StringBuilder();
                }
            }
            else if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "rPh")
            {
                reader.Skip(); // phonetic run: not part of the text
                continue;
            }
            else if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "t" && current is not null)
            {
                current.Append(reader.ReadElementContentAsString());
                continue;
            }
            else if (reader.NodeType == XmlNodeType.EndElement && reader.LocalName == "si" && current is not null)
            {
                list.Add(current.ToString());
                current = null;
            }

            reader.Read();
        }

        return list;
    }

    private static HashSet<int> ReadDateStyles(ZipArchive zip)
    {
        var custom = new Dictionary<int, string>();
        var xfs = new List<int>();
        using var reader = Open(zip, "xl/styles.xml");
        var inCellXfs = false;
        while (reader is not null && reader.Read())
        {
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "numFmt"
                && int.TryParse(reader.GetAttribute("numFmtId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
            {
                custom[id] = reader.GetAttribute("formatCode") ?? string.Empty;
            }
            else if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "cellXfs" && !reader.IsEmptyElement)
            {
                inCellXfs = true;
            }
            else if (reader.NodeType == XmlNodeType.EndElement && reader.LocalName == "cellXfs")
            {
                inCellXfs = false;
            }
            else if (inCellXfs && reader.NodeType == XmlNodeType.Element && reader.LocalName == "xf")
            {
                xfs.Add(int.TryParse(reader.GetAttribute("numFmtId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var f) ? f : 0);
            }
        }

        var dates = new HashSet<int>();
        for (var i = 0; i < xfs.Count; i++)
        {
            var fmt = xfs[i];
            if (BuiltInDateFormats.Contains(fmt) || (custom.TryGetValue(fmt, out var code) && IsDateFormat(code)))
            {
                dates.Add(i);
            }
        }

        return dates;
    }

    /// <summary>A custom number format is a date when, outside quoted text and [..] sections, it uses day / month / year / hour letters.</summary>
    internal static bool IsDateFormat(string code)
    {
        var plain = new StringBuilder();
        var quoted = false;
        var bracket = false;
        foreach (var ch in code)
        {
            if (ch == '"')
            {
                quoted = !quoted;
            }
            else if (!quoted && ch == '[')
            {
                bracket = true;
            }
            else if (!quoted && ch == ']')
            {
                bracket = false;
            }
            else if (!quoted && !bracket)
            {
                plain.Append(char.ToLowerInvariant(ch));
            }
        }

        var text = plain.ToString();
        return text.IndexOfAny(['d', 'm', 'y', 'h']) >= 0 && !text.Contains("general", StringComparison.Ordinal);
    }

    private static XlsxSheet ReadSheet(ZipArchive zip, string name, string target, List<string> shared, HashSet<int> dateStyles)
    {
        var rows = new SortedDictionary<int, Dictionary<int, object>>();
        using var reader = Open(zip, target);
        if (reader is null)
        {
            return new XlsxSheet(name, []);
        }

        var currentRow = 0;
        var nextColumn = 0;
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "row")
            {
                currentRow = int.TryParse(reader.GetAttribute("r"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var r) ? r : currentRow + 1;
                nextColumn = 0;
            }
            else if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "c")
            {
                var reference = reader.GetAttribute("r");
                var column = reference is null ? nextColumn : ColumnIndex(reference);
                nextColumn = column + 1;
                var type = reader.GetAttribute("t");
                var style = int.TryParse(reader.GetAttribute("s"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) ? s : 0;
                var (raw, inline) = ReadCellContent(reader);
                var value = Convert(type, raw, inline, style, shared, dateStyles);
                if (value is not null)
                {
                    if (!rows.TryGetValue(currentRow, out var cells))
                    {
                        rows[currentRow] = cells = [];
                    }

                    cells[column] = value;
                }
            }
        }

        return new XlsxSheet(name, rows.Select(kv => (kv.Key, (IReadOnlyDictionary<int, object>)kv.Value)).ToList());
    }

    private static (string? Raw, string? Inline) ReadCellContent(XmlReader reader)
    {
        if (reader.IsEmptyElement)
        {
            return (null, null);
        }

        string? raw = null;
        StringBuilder? inline = null;
        var depth = reader.Depth;
        while (reader.Read() && !(reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth))
        {
            if (reader.NodeType != XmlNodeType.Element)
            {
                continue;
            }

            if (reader.LocalName == "v")
            {
                raw = reader.ReadElementContentAsString();
                if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth)
                {
                    break;
                }
            }
            else if (reader.LocalName == "t")
            {
                (inline ??= new StringBuilder()).Append(reader.ReadElementContentAsString());
                if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth)
                {
                    break;
                }
            }
        }

        return (raw, inline?.ToString());
    }

    private static object? Convert(string? type, string? raw, string? inline, int style, List<string> shared, HashSet<int> dateStyles)
    {
        switch (type)
        {
            case "s":
                return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) && i >= 0 && i < shared.Count ? shared[i] : null;
            case "inlineStr":
                return inline;
            case "str":
                return raw;
            case "b":
                return raw == "1";
            case "e":
                return null;
            default:
                if (raw is null || !double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
                {
                    return raw;
                }

                return dateStyles.Contains(style) && number is > 0 and < 2958466 ? DateTime.FromOADate(number) : number;
        }
    }

    /// <summary>"B9" → 1; "AA3" → 26.</summary>
    internal static int ColumnIndex(string reference)
    {
        var column = 0;
        foreach (var ch in reference)
        {
            if (!char.IsAsciiLetter(ch))
            {
                break;
            }

            column = (column * 26) + (char.ToUpperInvariant(ch) - 'A' + 1);
        }

        return column - 1;
    }
}
