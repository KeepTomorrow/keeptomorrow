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

    private static readonly (string Path, string Name, object Value)[] Values =
    [
        .. new[] { @"SOFTWARE\Policies\Google\Chrome", @"SOFTWARE\Policies\Microsoft\Edge", Brave }.SelectMany(chromium =>
            new (string, string, object)[] { (chromium, "DnsOverHttpsMode", "off"), (chromium, "ProxySettings", NoProxy) }),
        (Brave, "TorDisabled", 1),
        (Firefox + @"\DNSOverHTTPS", "Enabled", 0),
        (Firefox + @"\DNSOverHTTPS", "Locked", 1),
        (Firefox + @"\Proxy", "Mode", "none"),
        (Firefox + @"\Proxy", "Locked", 1),
        (@"SOFTWARE\Policies\Microsoft\Windows\CurrentVersion\Internet Settings", "ProxySettingsPerUser", 0),
    ];

    public static bool AreApplied() => Values.All(value => Read(value.Path, value.Name)?.Equals(value.Value) == true);

    public static void Apply()
    {
        foreach (var (path, name, value) in Values)
        {
            using var key = Registry.LocalMachine.CreateSubKey(path);
            key.SetValue(name, value);
        }
    }

    /// <summary>Removes our values, and the keys they leave empty.</summary>
    public static void Remove()
    {
        foreach (var (path, name, _) in Values)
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
