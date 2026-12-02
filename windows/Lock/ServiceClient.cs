using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace KeepTomorrow.Lock;

/// <summary>
/// The app's end of the pipe. Before it sends anything, it checks that the pipe belongs to our
/// service, so a program posing as it can't catch the trusted person's PIN.
/// </summary>
/// <param name="serviceProcessId">The process our service runs in, or null if it isn't running.</param>
public sealed class ServiceClient(string pipeName, Func<int?> serviceProcessId)
{
    private const int ConnectTimeoutMs = 5000;
    private static readonly TimeSpan AnswerTimeout = TimeSpan.FromSeconds(60);

    private static readonly Response NotRunning =
        new(false, "KeepTomorrow's service isn't answering. Please restart the PC.");

    private static readonly Response NotVerified =
        new(false, "Something other than KeepTomorrow's service answered, so nothing was sent. Please restart the PC.");

    public ServiceClient() : this(Protocol.PipeName, () => ServiceProcessId(Protocol.ServiceName)) { }

    /// <summary>Sends one request. If the service can't be reached or verified, the answer has no status.</summary>
    public async Task<Response> SendAsync(Request request)
    {
        if (serviceProcessId() is null) return NotRunning; // Don't wait for a pipe that won't come.
        try
        {
            await using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await pipe.ConnectAsync(ConnectTimeoutMs);
            if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var serverId) || serverId != serviceProcessId()) return NotVerified;

            using var timeout = new CancellationTokenSource(AnswerTimeout);
            await pipe.WriteAsync(Protocol.Utf8.GetBytes(JsonSerializer.Serialize(request, Protocol.Json) + "\n"), timeout.Token);
            using var reader = new StreamReader(pipe, Protocol.Utf8);
            return JsonSerializer.Deserialize<Response>(await reader.ReadLineAsync(timeout.Token) ?? "", Protocol.Json) ?? NotRunning;
        }
        catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException or JsonException or UnauthorizedAccessException)
        {
            return NotRunning;
        }
    }

    /// <summary>The process a Windows service runs in, or null if it isn't running. Any user may ask.</summary>
    internal static int? ServiceProcessId(string name)
    {
        using var manager = OpenSCManager(null, null, ScManagerConnect);
        using var service = OpenService(manager, name, ServiceQueryStatus);
        return !service.IsInvalid && QueryServiceStatusEx(service, ScStatusProcessInfo, out var status, Marshal.SizeOf<ServiceStatus>(), out _)
            && status.ProcessId != 0 ? status.ProcessId : null;
    }

    private const uint ScManagerConnect = 0x0001;
    private const uint ServiceQueryStatus = 0x0004;
    private const int ScStatusProcessInfo = 0;

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out int processId);

    [DllImport("advapi32.dll", EntryPoint = "OpenSCManagerW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ServiceHandle OpenSCManager(string? machine, string? database, uint access);

    [DllImport("advapi32.dll", EntryPoint = "OpenServiceW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ServiceHandle OpenService(ServiceHandle manager, string name, uint access);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryServiceStatusEx(ServiceHandle service, int level, out ServiceStatus status, int size, out int needed);

    [DllImport("advapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseServiceHandle(IntPtr handle);

    private sealed class ServiceHandle() : SafeHandleZeroOrMinusOneIsInvalid(ownsHandle: true)
    {
        protected override bool ReleaseHandle() => CloseServiceHandle(handle);
    }

    /// <summary>SERVICE_STATUS_PROCESS.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus
    {
        public int Type, State, ControlsAccepted, ExitCode, ServiceExitCode, CheckPoint, WaitHint, ProcessId, Flags;
    }
}
