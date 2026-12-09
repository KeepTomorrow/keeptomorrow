using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace KeepTomorrow.PhoneSetup;

internal sealed record AdbReply(bool Ok, string Text, string Error = "");

internal sealed class AdbClient(string executable, int port)
{
    public async Task<AdbReply> RunAsync(string[] args, CancellationToken ct, int seconds = 30, string? input = null)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(seconds));
        var token = limit.Token;
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8
        };
        start.Environment.Remove("ADB_SERVER_SOCKET");
        start.Environment.Remove("ANDROID_ADB_SERVER_ADDRESS");
        start.Environment.Remove("ADB_TRACE");
        start.Environment["ADB_MDNS_AUTO_CONNECT"] = "0";
        start.Environment["ADB_LOCAL_TRANSPORT_MAX_PORT"] = "0";
        start.ArgumentList.Add("-P");
        start.ArgumentList.Add(port.ToString(CultureInfo.InvariantCulture));
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = new Process { StartInfo = start };
        try
        {
            await CheckServerAsync(token);
            process.Start();
            try
            {
                var output = process.StandardOutput.ReadToEndAsync(token);
                var error = process.StandardError.ReadToEndAsync(token);
                if (input is not null) await process.StandardInput.WriteAsync((input + "\n").AsMemory(), token);
                process.StandardInput.Close();
                await process.WaitForExitAsync(token);
                return new(process.ExitCode == 0, await output, await error);
            }
            finally
            {
                if (!process.HasExited) process.Kill(); // Only our client; the shared adb server stays up.
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new SetupFailureException(
                "The phone did not answer in time.",
                [
                    "Keep the phone unlocked and the pairing or debugging screen open.",
                    "Turn off any VPN on both your phone and this PC.",
                    "Make sure both devices are on the same Wi-Fi network (not Guest Wi-Fi), or connect with a USB data cable."
                ],
                suggestUsb: true);
        }
        catch (Exception ex) when (ex is IOException or SocketException or Win32Exception)
        {
            throw new InvalidOperationException("The Android connection could not be opened. Check the connection and try again.");
        }
    }

    // adb normally kills a server using another protocol version. Leave other tools' sessions alone.
    private async Task CheckServerAsync(CancellationToken ct)
    {
        using var connection = new TcpClient();
        try { await connection.ConnectAsync(IPAddress.Loopback, port, ct); }
        catch (SocketException e) when (e.SocketErrorCode == SocketError.ConnectionRefused) { return; }
        using var stream = connection.GetStream();
        await stream.WriteAsync("000chost:version"u8.ToArray(), ct);
        var reply = new byte[12];
        await stream.ReadExactlyAsync(reply, ct);
        if (!reply.AsSpan().SequenceEqual("OKAY00040029"u8))
            throw new InvalidOperationException("Another Android tool is using an incompatible connection. Close it yourself before retrying setup.");
    }
}
