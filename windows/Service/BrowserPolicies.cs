using Microsoft.Win32;

namespace KeepTomorrow.Service;

/// <summary>Stops browsers from using their own encrypted DNS, which would skip our filter.</summary>
internal static class BrowserPolicies
{
    private static readonly string[] Chromium =
    [
        @"SOFTWARE\Policies\Google\Chrome",
        @"SOFTWARE\Policies\Microsoft\Edge",
        @"SOFTWARE\Policies\BraveSoftware\Brave",
    ];
    private const string Firefox = @"SOFTWARE\Policies\Mozilla\Firefox\DNSOverHTTPS";

    public static bool AreApplied() =>
        Chromium.All(path => Read(path, "DnsOverHttpsMode") is "off") &&
        Read(Firefox, "Enabled") is 0 && Read(Firefox, "Locked") is 1;

    public static void Apply()
    {
        foreach (var path in Chromium)
        {
            using var key = Registry.LocalMachine.CreateSubKey(path);
            key.SetValue("DnsOverHttpsMode", "off");
        }
        using var firefox = Registry.LocalMachine.CreateSubKey(Firefox);
        firefox.SetValue("Enabled", 0);
        firefox.SetValue("Locked", 1);
    }

    public static void Remove()
    {
        foreach (var path in Chromium)
        {
            using var key = Registry.LocalMachine.OpenSubKey(path, writable: true);
            key?.DeleteValue("DnsOverHttpsMode", throwOnMissingValue: false);
        }
        Registry.LocalMachine.DeleteSubKeyTree(Firefox, throwOnMissingSubKey: false);
    }

    private static object? Read(string path, string name)
    {
        using var key = Registry.LocalMachine.OpenSubKey(path);
        return key?.GetValue(name);
    }
}
