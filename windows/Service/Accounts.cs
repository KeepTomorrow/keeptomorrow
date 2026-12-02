using System.DirectoryServices.AccountManagement;
using System.Security.Principal;
using KeepTomorrow.Lock;

namespace KeepTomorrow.Service;

/// <summary>Local Windows accounts: our admin account, and the locked user's admin rights.</summary>
internal static class Accounts
{
    private static readonly string Administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null).Value;
    private static readonly string Users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null).Value;

    /// <summary>Enabled admin accounts besides ours and the user's. Any of them would be a way around the lock.</summary>
    public static List<string> OtherAdmins(string userSid)
    {
        using var machine = new PrincipalContext(ContextType.Machine);
        using var admins = Group(machine, Administrators);
        return
        [
            .. admins.GetMembers().OfType<UserPrincipal>()
                .Where(account => account.Enabled != false && account.Sid.Value != userSid && account.Name != Protocol.AdminAccount)
                .Select(account => account.Name),
        ];
    }

    public static bool IsAdmin(string userSid)
    {
        using var machine = new PrincipalContext(ContextType.Machine);
        using var admins = Group(machine, Administrators);
        return admins.Members.Contains(machine, IdentityType.Sid, userSid);
    }

    /// <summary>Puts the user in Administrators, or takes them out (they stay in Users).</summary>
    public static void SetAdmin(string userSid, bool admin)
    {
        using var machine = new PrincipalContext(ContextType.Machine);
        if (!admin) AddTo(machine, Users, userSid);
        using var admins = Group(machine, Administrators);
        if (admins.Members.Contains(machine, IdentityType.Sid, userSid) == admin) return;
        if (admin) admins.Members.Add(machine, IdentityType.Sid, userSid);
        else admins.Members.Remove(machine, IdentityType.Sid, userSid);
        admins.Save();
    }

    public static void CreateAdmin(string password)
    {
        using var machine = new PrincipalContext(ContextType.Machine);
        using var account = UserPrincipal.FindByIdentity(machine, IdentityType.SamAccountName, Protocol.AdminAccount)
            ?? new UserPrincipal(machine) { Name = Protocol.AdminAccount, Description = "Admin account held by KeepTomorrow while the PC is locked." };
        account.SetPassword(password);
        account.PasswordNeverExpires = true;
        account.Enabled = true;
        account.Save();
        AddTo(machine, Administrators, account.Sid.Value);
    }

    public static void DeleteAdmin()
    {
        using var machine = new PrincipalContext(ContextType.Machine);
        using var account = UserPrincipal.FindByIdentity(machine, IdentityType.SamAccountName, Protocol.AdminAccount);
        account?.Delete();
    }

    private static void AddTo(PrincipalContext machine, string groupSid, string userSid)
    {
        using var group = Group(machine, groupSid);
        if (group.Members.Contains(machine, IdentityType.Sid, userSid)) return;
        group.Members.Add(machine, IdentityType.Sid, userSid);
        group.Save();
    }

    private static GroupPrincipal Group(PrincipalContext machine, string sid) =>
        GroupPrincipal.FindByIdentity(machine, IdentityType.Sid, sid) ?? throw new InvalidOperationException($"No group {sid}");
}
