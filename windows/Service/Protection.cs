using Microsoft.Extensions.Logging;

namespace KeepTomorrow.Service;

/// <summary>The system settings that make Windows use our filter and nothing else.</summary>
internal static class Protection
{
    private static readonly (string Name, Func<bool> IsApplied, Action Apply, Action Remove)[] Parts =
    [
        ("DNS redirect", DnsRedirect.IsApplied, DnsRedirect.Apply, DnsRedirect.Remove),
        ("Firewall rules", Firewall.AreApplied, Firewall.Apply, Firewall.Remove),
        ("Browser policies", BrowserPolicies.AreApplied, BrowserPolicies.Apply, BrowserPolicies.Remove),
    ];

    /// <summary>Puts back whatever is missing. Cheap when nothing is.</summary>
    public static void Ensure(ILogger log)
    {
        foreach (var part in Parts.Where(part => !part.IsApplied()))
        {
            try
            {
                part.Apply();
                log.LogInformation("{Part} applied", part.Name);
            }
            catch (Exception e)
            {
                log.LogError(e, "{Part} couldn't be applied", part.Name);
            }
        }
    }

    /// <summary>The parts that aren't in place right now, for the app to show.</summary>
    public static string[] Missing() => [.. Parts.Where(part => !part.IsApplied()).Select(part => part.Name)];

    public static void Remove()
    {
        foreach (var part in Parts) part.Remove();
    }
}
