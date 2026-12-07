using Microsoft.Win32;

namespace KeepTomorrow.Service;

/// <summary>
/// Stops browsers from skipping our filter: with their own encrypted DNS, or with a proxy or Tor, which look names
/// up elsewhere. Windows' own proxy settings become the PC's, which only an admin can change.
/// </summary>
internal static class BrowserPolicies
{
    private const string Brave = @"SOFTWARE\Policies\BraveSoftware\Brave";
    private const string Firefox = @"SOFTWARE\Policies\Mozilla\Firefox";
    private const string NoProxy = """{"ProxyMode":"direct"}""";

    private static readonly (string Path, string Name, object Value)[] DnsValues =
    [
        .. new[] { @"SOFTWARE\Policies\Google\Chrome", @"SOFTWARE\Policies\Microsoft\Edge", Brave }
            .Select(chromium => (chromium, "DnsOverHttpsMode", (object)"off")),
        (Firefox + @"\DNSOverHTTPS", "Enabled", 0),
        (Firefox + @"\DNSOverHTTPS", "Locked", 1),
    ];

    private static readonly (string Path, string Name, object Value)[] ProxyValues =
    [
        .. new[] { @"SOFTWARE\Policies\Google\Chrome", @"SOFTWARE\Policies\Microsoft\Edge", Brave }
            .Select(chromium => (chromium, "ProxySettings", (object)NoProxy)),
        (Brave, "TorDisabled", 1),
        (Firefox + @"\Proxy", "Mode", "none"),
        (Firefox + @"\Proxy", "Locked", 1),
        (@"SOFTWARE\Policies\Microsoft\Windows\CurrentVersion\Internet Settings", "ProxySettingsPerUser", 0),
    ];

    public static bool AreApplied(bool blockProxies = true) =>
        DnsValues.All(Has) && (blockProxies ? ProxyValues.All(Has) : ProxyValues.All(Absent));

    public static void Apply(bool blockProxies = true)
    {
        Write(DnsValues);
        if (blockProxies) Write(ProxyValues);
        else Delete(ProxyValues);
    }

    /// <summary>Removes our values, and the keys they leave empty.</summary>
    public static void Remove()
    {
        Delete(DnsValues);
        Delete(ProxyValues);
    }

    private static bool Has((string Path, string Name, object Value) item) =>
        Read(item.Path, item.Name)?.Equals(item.Value) == true;

    private static bool Absent((string Path, string Name, object Value) item) =>
        Read(item.Path, item.Name) is null;

    private static void Write(IEnumerable<(string Path, string Name, object Value)> items)
    {
        foreach (var (path, name, value) in items)
        {
            using var key = Registry.LocalMachine.CreateSubKey(path);
            key.SetValue(name, value);
        }
    }

    private static void Delete(IEnumerable<(string Path, string Name, object Value)> items)
    {
        foreach (var (path, name, _) in items)
        {
            using (var key = Registry.LocalMachine.OpenSubKey(path, writable: true))
            {
                if (key is null) continue;
                key.DeleteValue(name, throwOnMissingValue: false);
                if (key.ValueCount > 0 || key.SubKeyCount > 0) continue;
            }
            Registry.LocalMachine.DeleteSubKey(path, throwOnMissingSubKey: false);
        }
    }

    private static object? Read(string path, string name)
    {
        using var key = Registry.LocalMachine.OpenSubKey(path);
        return key?.GetValue(name);
    }
}
