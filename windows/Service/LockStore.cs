using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using KeepTomorrow.Lock;

namespace KeepTomorrow.Service;

/// <summary>
/// Keeps the service's state in a folder only SYSTEM and administrators can open: the lock, the admin password,
/// what our server was told (with this PC's secret there) and downloaded lists. The password is also encrypted
/// for this PC (DPAPI), so a copy of the disk doesn't give it away.
/// </summary>
internal sealed class LockStore(string folder, bool protectFolder = true)
{
    private const string StateFile = "lock.json";
    private const string PasswordFile = "admin-password"; // Encrypted, kept on this PC only.

    public LockStore() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "KeepTomorrow"), protectFolder: true)
    {
    }

    public string Folder => folder;

    public LockState? Load() => Load<LockState>(StateFile);

    public void Save(LockState state) => Save(StateFile, state);

    /// <summary>A JSON file in the folder, or null if there's none.</summary>
    public T? Load<T>(string file) where T : class
    {
        var path = Path.Combine(folder, file);
        return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllBytes(path), Protocol.Json) : null;
    }

    public void Save<T>(string file, T value) => Write(file, JsonSerializer.SerializeToUtf8Bytes(value, Protocol.Json));

    public void SavePassword(string password) =>
        Write(PasswordFile, ProtectedData.Protect(Encoding.UTF8.GetBytes(password), null, DataProtectionScope.LocalMachine));

    public void ClearPassword() => File.Delete(Path.Combine(folder, PasswordFile));

    /// <summary>Lifts the lock's files. What the server was told stays, so it can still hear that the lock was removed.</summary>
    public void Clear()
    {
        File.Delete(Path.Combine(folder, StateFile));
        File.Delete(Path.Combine(folder, PasswordFile));
    }

    /// <summary>Writes a file in the folder (see <see cref="Replace"/>).</summary>
    public void Write(string file, byte[] bytes)
    {
        CreateFolder();
        Replace(Path.Combine(folder, file), bytes);
    }

    /// <summary>Creates the folder if needed, open to SYSTEM and administrators only, and returns it.</summary>
    public string CreateFolder()
    {
        var dir = Directory.CreateDirectory(folder);
        if (protectFolder) Protect(dir);
        return folder;
    }

    /// <summary>
    /// Writes a new file, flushes it to disk, then swaps it in, so a crash or power cut leaves the old file
    /// or the new one. Without the flush, NTFS could keep the swap but not the data. The file is always new,
    /// so it gets the folder's permissions, never those of a file someone left there.
    /// </summary>
    internal static void Replace(string path, byte[] bytes)
    {
        var temp = path + ".new";
        File.Delete(temp);
        using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            file.Write(bytes);
            file.Flush(flushToDisk: true);
        }
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Also takes the folder over, in case a user made it first: an owner could always change its permissions.</summary>
    private static void Protect(DirectoryInfo directory)
    {
        var security = new DirectorySecurity();
        security.SetOwner(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var sid in new[] { WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid })
        {
            security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(sid, null), FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        }
        directory.SetAccessControl(security);
    }
}
