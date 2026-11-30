using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Clinic.PatientImport;

/// <summary>The outcome of reading a phone cell: a canonical Egyptian mobile, or the digits of something that is not one.</summary>
internal sealed record PhoneValue(string? Canonical, string Digits)
{
    public bool IsMissing => Digits.Length == 0;
    public bool IsValid => Canonical is not null;
}

/// <summary>
/// Matching keys for the import — never stored as the patient's name. Names: Arabic letter variants unified, diacritics and tatweel
/// removed, spaces collapsed. Phones: Arabic-Indic digits converted, separators dropped, +20 / 0020 / 20 → 0, and a 10-digit mobile that
/// lost its leading 0 (Excel stored it as a number) gets it back; only 01[0125] + 8 digits is a valid Egyptian mobile.
/// </summary>
internal static partial class Identity
{
    [GeneratedRegex(@"[ً-ٰٟـ]")]
    private static partial Regex Diacritics();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"(?<=^|\s)(عبد|ابو)\s+")]
    private static partial Regex CompoundPrefix();

    [GeneratedRegex(@"^(?:0020|20)(1[0125]\d{8})$")]
    private static partial Regex International();

    [GeneratedRegex(@"^1[0125]\d{8}$")]
    private static partial Regex MissingLeadingZero();

    [GeneratedRegex(@"^01[0125]\d{8}$")]
    private static partial Regex EgyptianMobile();

    private static readonly Dictionary<char, char> Digits = "٠١٢٣٤٥٦٧٨٩۰۱۲۳۴۵۶۷۸۹"
        .Select((c, i) => (c, d: (char)('0' + (i % 10)))).ToDictionary(x => x.c, x => x.d);

    /// <summary>The name as written, trimmed, single spaces — what is stored.</summary>
    public static string Display(string name) => Spaces().Replace(name, " ").Trim();

    public static string NameKey(string name)
    {
        var s = Diacritics().Replace(Display(name), string.Empty);
        s = s.Replace('أ', 'ا').Replace('إ', 'ا').Replace('آ', 'ا').Replace('ٱ', 'ا').Replace('ى', 'ي').Replace('ة', 'ه')
             .Replace('ؤ', 'و').Replace('ئ', 'ي');
        s = CompoundPrefix().Replace(s, m => m.Groups[1].Value);
        return Spaces().Replace(s, " ").Trim().ToLowerInvariant();
    }

    public static int Words(string nameKey) => nameKey.Length == 0 ? 0 : nameKey.Split(' ').Length;

    public static PhoneValue Phone(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return new PhoneValue(null, string.Empty);
        }

        var digits = new string(raw.Select(c => Digits.TryGetValue(c, out var d) ? d : c).Where(char.IsAsciiDigit).ToArray());
        var canonical = International().Match(digits) is { Success: true } m ? "0" + m.Groups[1].Value
            : MissingLeadingZero().IsMatch(digits) ? "0" + digits
            : EgyptianMobile().IsMatch(digits) ? digits
            : null;
        return new PhoneValue(canonical, digits);
    }

    /// <summary>One name's words are the first words of the other («محمد احمد» ⊂ «محمد احمد علي»).</summary>
    public static bool ExtendsOrEquals(string shorterKey, string longerKey)
    {
        var a = shorterKey.Split(' ');
        var b = longerKey.Split(' ');
        return a.Length <= b.Length && a.SequenceEqual(b.Take(a.Length));
    }

    /// <summary>Edit distance ≤ 2 between two names of similar length: a likely spelling difference of one person.</summary>
    public static bool NearlyIdentical(string a, string b)
    {
        if (a == b)
        {
            return true;
        }

        if (Math.Abs(a.Length - b.Length) > 2 || Math.Min(a.Length, b.Length) < 5)
        {
            return false;
        }

        var previous = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var current = new int[b.Length + 1];
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                current[j] = Math.Min(Math.Min(previous[j] + 1, current[j - 1] + 1), previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            }

            previous = current;
        }

        return previous[b.Length] <= 2;
    }

    /// <summary>Two phones of equal length differing in exactly one digit: a likely typing mistake.</summary>
    public static bool OneDigitApart(string a, string b) => a.Length == b.Length && a.Zip(b).Count(p => p.First != p.Second) == 1;

    private static readonly Guid Namespace = new("5b0d6c2e-8f1a-4c37-9d1e-2a7f3e6b9c41");

    /// <summary>RFC 4122 version-5 UUID of the canonical identity: the same source person always gets the same Idempotency-Key.</summary>
    public static Guid StableKey(string identity)
    {
        var ns = Namespace.ToByteArray(bigEndian: true);
        var name = Encoding.UTF8.GetBytes(identity);
        var hash = SHA1.HashData([.. ns, .. name]);
        var bytes = hash[..16];
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x50);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes, bigEndian: true);
    }
}
