namespace Clinic.SharedKernel.Validation;

/// <summary>
/// The duplicate-phone match the Sales registration form already used: two phones are the same when their digits are equal, and fewer
/// than six digits never match. Server-side for the Moderator duplicate check (Owner decision 2026-11-03). No phone format is imposed:
/// phones stay free text of at most 32 characters, as before.
/// </summary>
public static class PhoneDigits
{
    public const int MinimumForMatch = 6;

    public static string Of(string? phone) => phone is null ? string.Empty : new string(phone.Where(char.IsAsciiDigit).ToArray());
}
