using System.Text;
using System.Text.RegularExpressions;

namespace KeepTomorrow.Filter;

/// <summary>"This site is wrongly blocked" reports. Only the domain is sent, nothing about the PC. The same rules as on Android.</summary>
public static partial class Reports
{
    /// <summary>The domain in what the user typed: a name or a pasted link. Null if there isn't one.</summary>
    public static string? DomainFrom(string input)
    {
        var text = input.Trim();
        // A scheme counts at the start of a word or after a bracket or quote, not inside a link:
        // "a.example/?next=https://b.example" stays a.example.
        var scheme = Scheme().Match(text);
        var host = Before(Before(Before(scheme.Success ? text[(scheme.Index + scheme.Length)..] : text, '/'), '?'), '#');
        return Blocklist.Normalize(Before(host[(host.LastIndexOf('@') + 1)..], ':'));
    }

    /// <summary>Sends a report to our server, which <paramref name="http"/> points at. False if it didn't arrive.</summary>
    public static async Task<bool> SendAsync(HttpClient http, string domain)
    {
        // Normalize() only lets through letters, digits, dots, dashes and underscores, so no escaping is needed.
        using var body = new StringContent($$"""{"domain":"{{domain}}"}""", Encoding.UTF8, "application/json");
        try
        {
            using var response = await http.PostAsync("/api/report", body);
            return response.IsSuccessStatusCode;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        {
            return false;
        }
    }

    [GeneratedRegex("""(^|[\s<("'\[])[A-Za-z][A-Za-z0-9+.-]*://""")]
    private static partial Regex Scheme();

    private static string Before(string text, char end) => text.IndexOf(end) is var i and >= 0 ? text[..i] : text;
}
