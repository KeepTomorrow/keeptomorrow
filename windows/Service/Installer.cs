using System.Diagnostics;
using KeepTomorrow.Lock;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;

namespace KeepTomorrow.Service;

/// <summary>Registers the service with Windows (<c>install</c>) or removes it and every setting (<c>uninstall</c>).</summary>
internal static class Installer
{
    private const string SafeModeKey = @"SYSTEM\CurrentControlSet\Control\SafeBoot\Network\" + Protocol.ServiceName;

    public static int Run(string command)
    {
        if (!Environment.IsPrivilegedProcess)
        {
            Console.Error.WriteLine("Run this as administrator.");
            return 1;
        }
        if (command == "install") Install();
        else Uninstall();
        return 0;
    }

    private static void Install()
    {
        Sc("create", Protocol.ServiceName, "binPath=", $"\"{Environment.ProcessPath}\"", "start=", "auto", "DisplayName=", "KeepTomorrow");
        Sc("description", Protocol.ServiceName, "Blocks gambling sites.");
        Sc("failure", Protocol.ServiceName, "reset=", "86400", "actions=", "restart/1000/restart/1000/restart/5000"); // Come back if it crashes.
        using (var safeMode = Registry.LocalMachine.CreateSubKey(SafeModeKey)) safeMode.SetValue("", "Service"); // Run in safe mode too.
        Sc("start", Protocol.ServiceName);
    }

    private static void Uninstall()
    {
        Sc("stop", Protocol.ServiceName);
        var store = new LockStore();
        using var http = Server.Client();
        var alerts = new Alerts(store, new Api(http));
        var lifted = new WindowsLock(store, alerts, new Lists(store.Folder, http), NullLogger<WindowsLock>.Instance).RemoveIfLocked();
        if (!lifted) Console.Error.WriteLine("The lock file can't be read, so the accounts are left as they are.");
        Protection.Remove(); // Always, so the PC never keeps a DNS redirect to a service that's gone.
        Registry.LocalMachine.DeleteSubKeyTree(SafeModeKey, throwOnMissingSubKey: false);
        Sc("delete", Protocol.ServiceName);
        if (!lifted) return;
        TellServer(alerts); // Now that names resolve without the service.
        if (Directory.Exists(store.Folder)) Directory.Delete(store.Folder, recursive: true);
    }

    /// <summary>
    /// Tells the server the lock was removed, if the service couldn't yet, so it emails a trusted person.
    /// Offline, they hear when check-ins stop instead.
    /// </summary>
    private static void TellServer(Alerts alerts)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            alerts.SyncAsync(null, timeout.Token).GetAwaiter().GetResult();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"Couldn't reach the server: {e.Message}");
        }
    }

    private static void Sc(params string[] args)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "sc.exe"), args) { RedirectStandardOutput = true };
        using var process = Process.Start(start)!;
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();
    }
}
