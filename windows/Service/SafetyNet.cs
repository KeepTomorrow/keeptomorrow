using System.Security;

namespace KeepTomorrow.Service;

/// <summary>
/// Lifts the lock if the service stops working for good, say after a bad update or when an antivirus removed it,
/// so the PC can't stay stuck without admin rights and without names resolving. While the PC is locked, a Windows
/// task runs safety-net.ps1 daily, apart from the service. Once the service hasn't run for as many days as an
/// unlock takes, the script gives the user their admin rights and normal DNS back.
/// </summary>
internal sealed class SafetyNet(LockStore store)
{
    private const string Task = "KeepTomorrow";
    private const string AliveFile = "alive";
    private const string ScriptFile = "safety-net.ps1";

    private string Script => Path.Combine(store.Folder, ScriptFile);

    /// <summary>Shows the service is alive. Called every 5 minutes, never right at start, so a service that keeps crashing doesn't count.</summary>
    public void Beat()
    {
        var alive = Path.Combine(store.Folder, AliveFile);
        if (File.Exists(alive)) File.SetLastWriteTimeUtc(alive, DateTime.UtcNow); // Works on a full disk too.
        else store.Write(AliveFile, []);
    }

    /// <summary>Sets the task up to free <paramref name="userSid"/> once the service has been gone for <paramref name="days"/> days.</summary>
    public void Arm(string userSid, int days)
    {
        Beat();
        using (var script = typeof(SafetyNet).Assembly.GetManifestResourceStream(ScriptFile)!)
        using (var bytes = new MemoryStream())
        {
            script.CopyTo(bytes);
            store.Write(ScriptFile, bytes.ToArray());
        }
        PowerShell.Run($"Register-ScheduledTask -TaskName {Task} -Force -Xml '{TaskXml(userSid, days)}' | Out-Null");
    }

    /// <summary>A task left behind does no harm: it only acts once the service has been gone for days, and then frees the PC.</summary>
    public void Disarm()
    {
        try
        {
            PowerShell.Run($"Unregister-ScheduledTask -TaskName {Task} -Confirm:$false -ErrorAction SilentlyContinue");
            File.Delete(Script);
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
        {
            // See above.
        }
    }

    /// <summary>Runs the script as SYSTEM daily at noon, or as soon as the PC is on after that.</summary>
    internal string TaskXml(string userSid, int days)
    {
        var powerShell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        var arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{Script}\" -User {userSid} -Days {days}";
        return $"""
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <Triggers>
                <CalendarTrigger>
                  <StartBoundary>2026-01-01T12:00:00</StartBoundary>
                  <ScheduleByDay><DaysInterval>1</DaysInterval></ScheduleByDay>
                </CalendarTrigger>
              </Triggers>
              <Principals><Principal><UserId>S-1-5-18</UserId><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
              <Settings>
                <StartWhenAvailable>true</StartWhenAvailable>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <ExecutionTimeLimit>PT1H</ExecutionTimeLimit>
              </Settings>
              <Actions><Exec><Command>{SecurityElement.Escape(powerShell)}</Command><Arguments>{SecurityElement.Escape(arguments)}</Arguments></Exec></Actions>
            </Task>
            """.ReplaceLineEndings(" ");
    }
}
