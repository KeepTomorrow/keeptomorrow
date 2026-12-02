using Microsoft.Win32;

namespace KeepTomorrow.Service;

/// <summary>
/// Stops the user's programs from skipping our filter: no DNS to other servers, and no encrypted
/// DNS to the big public resolvers. The rules only cover programs the person runs (interactive
/// users), so our service, running as LocalSystem, still reaches the network's DNS.
/// </summary>
internal static class Firewall
{
    private const string Group = "KeepTomorrow";
    private const string InteractiveUsers = "D:(A;;CC;;;IU)";
    private const string RulesKey = @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\FirewallRules";

    /// <summary>Cloudflare, Google, Quad9, OpenDNS and AdGuard, IPv4 and IPv6. Same as Android.</summary>
    private static readonly string[] PublicDns =
    [
        "1.1.1.1", "1.0.0.1", "2606:4700:4700::1111", "2606:4700:4700::1001",
        "8.8.8.8", "8.8.4.4", "2001:4860:4860::8888", "2001:4860:4860::8844",
        "9.9.9.9", "149.112.112.112", "2620:fe::fe", "2620:fe::9",
        "208.67.222.222", "208.67.220.220",
        "94.140.14.14", "94.140.15.15",
    ];

    private static readonly (string Name, string Protocol, string Ports, string[]? To)[] Rules =
    [
        ("KeepTomorrow-DNS-UDP", "UDP", "53,853", null),
        ("KeepTomorrow-DNS-TCP", "TCP", "53,853", null),
        ("KeepTomorrow-DoH-TCP", "TCP", "443", PublicDns),
        ("KeepTomorrow-DoH-UDP", "UDP", "443", PublicDns), // HTTP/3
    ];

    public static bool AreApplied()
    {
        using var key = Registry.LocalMachine.OpenSubKey(RulesKey);
        var names = key?.GetValueNames() ?? [];
        return Rules.All(rule => names.Contains(rule.Name));
    }

    public static void Apply()
    {
        var commands = Rules.Select(rule =>
            $"New-NetFirewallRule -Name {rule.Name} -DisplayName '{rule.Name}' -Group {Group} -Direction Outbound " +
            $"-Action Block -Protocol {rule.Protocol} -RemotePort {rule.Ports} -LocalUser '{InteractiveUsers}'" +
            (rule.To is null ? "" : $" -RemoteAddress {string.Join(',', rule.To)}"));
        PowerShell.Run($"Remove-NetFirewallRule -Group {Group} -ErrorAction SilentlyContinue; " + string.Join("; ", commands));
    }

    public static void Remove() => PowerShell.Run($"Remove-NetFirewallRule -Group {Group} -ErrorAction SilentlyContinue");
}
