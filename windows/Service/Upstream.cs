using System.Net;
using System.Net.NetworkInformation;

namespace KeepTomorrow.Service;

/// <summary>
/// Where allowed names are looked up: the network's own DNS servers first, so local names and
/// captive portals keep working, then public ones. Re-read whenever the network changes.
/// </summary>
internal sealed class Upstream : IDisposable
{
    private static readonly IPEndPoint[] Fallback = [new(IPAddress.Parse("9.9.9.9"), 53), new(IPAddress.Parse("1.1.1.1"), 53)];

    private volatile IReadOnlyList<IPEndPoint> servers = Read();

    public Upstream() => NetworkChange.NetworkAddressChanged += OnNetworkChanged;

    public IReadOnlyList<IPEndPoint> Servers() => servers;

    public void Dispose() => NetworkChange.NetworkAddressChanged -= OnNetworkChanged;

    private void OnNetworkChanged(object? sender, EventArgs e) => servers = Read();

    private static IReadOnlyList<IPEndPoint> Read() =>
    [
        .. NetworkInterface.GetAllNetworkInterfaces()
            .Where(adapter => adapter.OperationalStatus == OperationalStatus.Up)
            .SelectMany(adapter => adapter.GetIPProperties().DnsAddresses)
            .Where(ip => !IPAddress.IsLoopback(ip) && !ip.IsIPv6SiteLocal) // fec0:0:0:ffff::1-3 are unused placeholders.
            .Distinct()
            .Select(ip => new IPEndPoint(ip, 53)),
        .. Fallback,
    ];
}
