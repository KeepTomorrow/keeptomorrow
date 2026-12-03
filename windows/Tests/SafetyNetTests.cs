using System.Xml.Linq;
using KeepTomorrow.Service;

namespace KeepTomorrow.Tests;

/// <summary>Never registers the task: that would change this PC. The sandbox runs it for real.</summary>
public sealed class SafetyNetTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("KeepTomorrowTest-").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void RunsTheScriptAsSystemForTheLockedUser()
    {
        using (var script = typeof(SafetyNet).Assembly.GetManifestResourceStream("safety-net.ps1")) Assert.NotNull(script);
        XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        var task = XElement.Parse(new SafetyNet(new LockStore(folder)).TaskXml("S-1-5-21-1-2-3-1001", 7));

        Assert.Equal("S-1-5-18", task.Descendants(ns + "UserId").Single().Value);
        Assert.Equal($"""-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "{folder}\safety-net.ps1" -User S-1-5-21-1-2-3-1001 -Days 7""",
            task.Descendants(ns + "Arguments").Single().Value);
    }

    [Fact]
    public void ABeatMakesTheServiceLookAlive()
    {
        var alive = Path.Combine(folder, "alive");
        File.WriteAllBytes(alive, []);
        File.SetLastWriteTimeUtc(alive, DateTime.UtcNow.AddDays(-8));
        new SafetyNet(new LockStore(folder)).Beat();

        Assert.InRange(DateTime.UtcNow - File.GetLastWriteTimeUtc(alive), TimeSpan.Zero, TimeSpan.FromMinutes(1));
    }
}
