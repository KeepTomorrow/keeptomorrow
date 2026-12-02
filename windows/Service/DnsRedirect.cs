using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace KeepTomorrow.Service;

/// <summary>
/// Sends every name Windows looks up to our filter, using a catch-all name resolution policy
/// (NRPT) rule. Windows applies it right away, on every network adapter, also ones added later.
/// </summary>
internal static class DnsRedirect
{
    private const string Key = @"SYSTEM\CurrentControlSet\Services\Dnscache\Parameters\DnsPolicyConfig\KeepTomorrow";
    private const string Servers = "127.0.0.1;::1";

    public static bool IsApplied()
    {
        using var key = Registry.LocalMachine.OpenSubKey(Key);
        return key?.GetValue("GenericDNSServers") is Servers;
    }

    public static void Apply()
    {
        using var key = Registry.LocalMachine.CreateSubKey(Key);
        key.SetValue("Name", new[] { "." }, RegistryValueKind.MultiString); // "." matches every name.
        key.SetValue("GenericDNSServers", Servers);
        key.SetValue("ConfigOptions", 8); // Use the servers above.
        key.SetValue("Version", 2);
    }

    public static void Remove() => Registry.LocalMachine.DeleteSubKeyTree(Key, throwOnMissingSubKey: false);

    /// <summary>Empties Windows' DNS cache, like <c>ipconfig /flushdns</c>.</summary>
    [DllImport("dnsapi.dll", EntryPoint = "DnsFlushResolverCache")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool FlushCache();
}
