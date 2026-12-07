using KeepTomorrow.Lock;
using Microsoft.Extensions.Logging;

namespace KeepTomorrow.Service;

/// <summary>The system settings that make Windows use our filter, scaled to the chosen restriction level.</summary>
internal static class Protection
{
    /// <summary>Puts back whatever is missing for <paramref name="level"/>, and drops stricter rules when on Light.</summary>
    public static void Ensure(ILogger log, RestrictionLevel level = RestrictionLevel.Strict)
    {
        var strict = Levels.BlocksBypasses(level);
        EnsurePart("DNS redirect", DnsRedirect.IsApplied, DnsRedirect.Apply, log);
        if (strict) EnsurePart("Firewall rules", Firewall.AreApplied, Firewall.Apply, log);
        else if (Firewall.AreApplied()) Try("Firewall rules", Firewall.Remove, log);
        EnsurePart("Browser policies", () => BrowserPolicies.AreApplied(strict), () => BrowserPolicies.Apply(strict), log);
    }

    /// <summary>The parts that aren't in place right now for <paramref name="level"/>, for the app to show.</summary>
    public static string[] Missing(RestrictionLevel level = RestrictionLevel.Strict)
    {
        var strict = Levels.BlocksBypasses(level);
        List<string> missing = [];
        if (!DnsRedirect.IsApplied()) missing.Add("DNS redirect");
        if (strict && !Firewall.AreApplied()) missing.Add("Firewall rules");
        if (!BrowserPolicies.AreApplied(strict)) missing.Add("Browser policies");
        return [.. missing];
    }

    public static void Remove()
    {
        DnsRedirect.Remove();
        Firewall.Remove();
        BrowserPolicies.Remove();
    }

    private static void EnsurePart(string name, Func<bool> applied, Action apply, ILogger log)
    {
        if (applied()) return;
        Try(name, apply, log, "{Part} applied");
    }

    private static void Try(string name, Action work, ILogger log, string? done = null)
    {
        try
        {
            work();
            if (done is not null) log.LogInformation(done, name);
        }
        catch (Exception e)
        {
            log.LogError(e, "{Part} couldn't be updated", name);
        }
    }
}
