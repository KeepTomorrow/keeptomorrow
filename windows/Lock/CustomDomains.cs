using System.Text.RegularExpressions;

namespace KeepTomorrow.Lock;

/// <summary>
/// Normalizes and validates user-added custom blocked domains (stored locally, never sent anywhere).
/// Rejects KeepTomorrow's own domain so updates and alerts can't be broken by mistake.
/// </summary>
public static partial class CustomDomains
{
    public const int MaxCount = 500;
    private const string OwnDomain = "keeptomorrow.app";

    /// <summary>Extracts a lowercase domain from a name or pasted URL, or null if invalid or protected.</summary>
    public static string? Parse(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var text = input.Trim();
        var scheme = Scheme().Match(text);
        var host = Before(Before(Before(scheme.Success ? text[(scheme.Index + scheme.Length)..] : text, '/'), '?'), '#');
        var candidate = Before(host[(host.LastIndexOf('@') + 1)..], ':').Trim().TrimEnd('.').ToLowerInvariant();
        if (candidate.Length is < 3 or > 253 || !candidate.Contains('.') || candidate[0] == '.' || candidate.Contains(".."))
            return null;
        foreach (var c in candidate)
        {
            if (!(char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '-' or '_' or '.')) return null;
        }
        return IsProtected(candidate) ? null : candidate;
    }

    public static bool IsProtected(string domain) =>
        domain.Equals(OwnDomain, StringComparison.Ordinal) || domain.EndsWith("." + OwnDomain, StringComparison.Ordinal);

    /// <summary>Normalizes, deduplicates and sorts a sequence of custom domain inputs.</summary>
    public static string[] NormalizeAll(IEnumerable<string>? inputs) =>
        [.. (inputs ?? []).Select(Parse).Where(d => d is not null).Select(d => d!).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    [GeneratedRegex("""(^|[\s<("'\[])[A-Za-z][A-Za-z0-9+.-]*://""")]
    private static partial Regex Scheme();

    private static string Before(string text, char end) => text.IndexOf(end) is var i and >= 0 ? text[..i] : text;
}
