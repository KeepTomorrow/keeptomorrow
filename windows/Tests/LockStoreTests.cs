using System.Security.AccessControl;
using System.Security.Principal;
using KeepTomorrow.Service;
using Microsoft.Extensions.Logging.Abstractions;

namespace KeepTomorrow.Tests;

/// <summary>Works in a temporary folder, never in the service's own.</summary>
public sealed class LockStoreTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("KeepTomorrowTest-").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void ReplacesAFileWhole()
    {
        var path = Path.Combine(folder, "lock.json");
        File.WriteAllText(path, "old state");
        File.WriteAllText(path + ".new", "left from a crash, and longer than the new state");
        LockStore.Replace(path, "new state"u8.ToArray());

        Assert.Equal("new state", File.ReadAllText(path));
        Assert.False(File.Exists(path + ".new"));
    }

    [Fact]
    public void GivesTheFileTheFolderPermissionsOnly()
    {
        var path = Path.Combine(folder, "lock.json");
        var left = new FileInfo(path + ".new");
        File.WriteAllText(left.FullName, "left by someone who wants to read the next lock file");
        var guests = new SecurityIdentifier(WellKnownSidType.BuiltinGuestsSid, null);
        var open = left.GetAccessControl();
        open.AddAccessRule(new FileSystemAccessRule(guests, FileSystemRights.FullControl, AccessControlType.Allow));
        left.SetAccessControl(open);
        LockStore.Replace(path, "new state"u8.ToArray());

        // Software on a PC may add rules of its own to new files, so this only looks for the one that was left.
        var rules = new FileInfo(path).GetAccessControl().GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier));
        Assert.DoesNotContain(rules.Cast<FileSystemAccessRule>(), rule => rule.IdentityReference.Equals(guests));
    }

    [Fact]
    public void KeepsEveryCategoryOnWhenTheLockFileIsDamaged()
    {
        File.WriteAllBytes(Path.Combine(folder, "lock.json"), new byte[100]); // Zeros, as a power cut can leave.
        IReadOnlyList<Category>? categories = null;
        NewLock().WatchCategories(on => categories = on);

        Assert.Equal(Enum.GetValues<Category>(), categories);
    }

    [Fact]
    public void UninstallingGetsPastADamagedLockFile()
    {
        var path = Path.Combine(folder, "lock.json");
        var windowsLock = NewLock();
        Assert.True(windowsLock.RemoveIfLocked()); // Not locked: nothing to do.

        File.WriteAllBytes(path, new byte[100]);
        Assert.False(windowsLock.RemoveIfLocked());
        Assert.True(File.Exists(path));
    }

    /// <summary>Never talks to a server: these tests don't lock or unlock.</summary>
    private WindowsLock NewLock()
    {
        var store = new LockStore(folder);
        return new WindowsLock(store, new Alerts(store, new Api(new HttpClient())), new Lists(folder, new HttpClient()), new SafetyNet(store),
            new ServerClock(), NullLogger<WindowsLock>.Instance);
    }
}
