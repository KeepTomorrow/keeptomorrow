using System.Diagnostics;

namespace KeepTomorrow.Service;

/// <summary>Runs Windows' own configuration commands.</summary>
internal static class PowerShell
{
    public static void Run(string script)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            ArgumentList = { "-NoProfile", "-NonInteractive", "-Command", "$ErrorActionPreference = 'Stop'; " + script },
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEnd();
        process.WaitForExit();
        output.Wait();
        if (process.ExitCode != 0) throw new InvalidOperationException(errors.Trim());
    }
}
