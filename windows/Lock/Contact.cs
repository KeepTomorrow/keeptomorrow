using System.Text.RegularExpressions;

namespace KeepTomorrow.Lock;

/// <summary>
/// Who gets the lock emails, and the user's first name to show in them. The app sends it only once the
/// user ticked the consent box, and the service takes it only with <see cref="Consent"/>.
/// </summary>
public sealed partial record Contact(string Email, string? Name, bool Consent, string? Locale = null)
{
    /// <summary>The address as the server keeps it, or null if it isn't one.</summary>
    public static string? ParseEmail(string input)
    {
        var email = input.Trim().ToLowerInvariant();
        return email.Length <= 254 && EmailPattern().IsMatch(email) ? email : null;
    }

    /// <summary>The first name is optional.</summary>
    public static bool IsName(string input) => string.IsNullOrWhiteSpace(input) || NamePattern().IsMatch(input.Trim());

    /// <summary>Optional two-letter UI language code sent to the server for trusted-person emails.</summary>
    public static bool IsLocale(string? input) => input is null || LocalePattern().IsMatch(input);

    /// <summary>What the user typed as a contact, or null if the server would refuse it.</summary>
    public static Contact? Of(string email, string name, string? locale = null) =>
        ParseEmail(email) is { } address && IsName(name) && IsLocale(locale)
            ? new(address, string.IsNullOrWhiteSpace(name) ? null : name.Trim(), Consent: true, Locale: locale)
            : null;

    /// <summary>Whether the service may send it: with consent, and exactly as <see cref="Of"/> makes it.</summary>
    public bool IsValid() => Consent && this == Of(Email, Name ?? "", Locale);

    // The server's checks (server/src/trusted.ts), so it never refuses what the app took.
    [GeneratedRegex("""^[^\s\p{Z}@<>()\[\],;:"]+@[a-z0-9-]+(\.[a-z0-9-]+)+\z""")]
    private static partial Regex EmailPattern();

    [GeneratedRegex("""^[\p{L}\p{M}'’ -]{1,40}\z""")]
    private static partial Regex NamePattern();

    [GeneratedRegex("""^[a-z]{2}\z""")]
    private static partial Regex LocalePattern();
}

/// <summary>Where the trusted person stands, as the app shows it. The same as on Android.</summary>
public enum Trusted { Sending, Waiting, Confirmed, Stopped, Limited, NotSent }
