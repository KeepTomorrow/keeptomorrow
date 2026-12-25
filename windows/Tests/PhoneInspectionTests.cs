using KeepTomorrow.PhoneSetup;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace KeepTomorrow.Tests;

public sealed class PhoneInspectionTests : IDisposable
{
    private readonly CultureInfo previousUiCulture = CultureInfo.CurrentUICulture;

    public PhoneInspectionTests()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
    }

    public void Dispose()
    {
        CultureInfo.CurrentUICulture = previousUiCulture;
    }
    private const string Users = "Users:\n    UserInfo{0:Owner:4c13} running\n";
    private const string Accounts = "User UserInfo{0:Owner:4c13}:\n  Accounts: 0\n";
    private const string Policy = """
        Current Device Policy Manager state:
          Enabled Device Admins (User 0, provisioningState: 0):

            mPasswordOwner=-1
          Device Owner Type: -1
        """;

    [Fact]
    public void FreshPersonalPhoneIsEligible()
    {
        var result = PhoneInspection.Read("29", false, "0", Users, Accounts, Policy, "null");
        Assert.True(result.Eligible);
        Assert.False(result.AlreadyOwner);
        Assert.All(result.Items, i => Assert.True(i.Passed));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PreviousOfficialApkOnlyResumesAnExistingOwner(bool alreadyOwner)
    {
        var current = new string('1', 64);
        Assert.NotEmpty(SetupDownloads.PreviousAppHashes);
        foreach (var hash in SetupDownloads.PreviousAppHashes)
        {
            var digest = hash + "  /data/app/fixture/base.apk";
            Assert.Equal(alreadyOwner, SetupDownloads.MatchesInstalledApp(digest, current, alreadyOwner));
        }
        Assert.False(SetupDownloads.MatchesInstalledApp(new string('0', 64) + "  /base.apk", current, alreadyOwner));
    }

    [Fact]
    public void UnrecognizedOutputIsUnknown()
    {
        var result = PhoneInspection.Read("no sdk", false, "?", "Users:\nunknown", "Accounts: 0", "policy unavailable", "unavailable");
        Assert.False(result.Eligible);
        Assert.All(result.Items, i => Assert.Null(i.Passed));
    }

    [Fact]
    public void ReportsAccountsAndExtraProfilesWithoutNames()
    {
        var result = PhoneInspection.Read("29", true, "10", Users + "UserInfo{10:Private:410}\n",
            Accounts.Replace("Accounts: 0", "Accounts: 2"), Policy, "null");
        Assert.False(result.Eligible);
        Assert.Equal(4, result.Items.Count(i => i.Passed == false));
        Assert.DoesNotContain(result.Items, i => i.Detail.Contains("Private"));
    }

    [Theory]
    [InlineData("example.work/.Admin")]
    [InlineData("app.keeptomorrow.other/.lock.AdminReceiver")]
    public void AnExistingAdminStopsSetup(string admin)
    {
        var policy = Policy.Replace("mPasswordOwner=-1", $"{admin}:\n    mPasswordOwner=-1");
        Assert.Equal(PhoneManagement.Other, PhoneInspection.Management(policy));
        var accounts = Accounts.Replace("Accounts: 0", "Accounts: 1");
        var blocked = PhoneInspection.Read("33", false, "0", Users, accounts, policy, "null");
        Assert.False(blocked.Eligible);
        Assert.Contains(blocked.Items, i => i.Detail.Contains("Keep your accounts in place"));
        var personal = PhoneInspection.Read("33", false, "0", Users, accounts, Policy, "null");
        Assert.Contains(personal.Items, i => i.Detail.Contains("remove the accounts from this phone"));
        Assert.Equal(PhoneManagement.Other, PhoneInspection.Management(Policy + "\n  Profile Owner (User 0):\n"));
    }

    [Fact]
    public void ConfirmsTheExactDeviceOwnerOnUserZero()
    {
        var policy = Policy.Replace("  Enabled", """
              Device Owner:
                admin=ComponentInfo{app.keeptomorrow/app.keeptomorrow.lock.AdminReceiver}
                User ID: 0
              Enabled
            """).Replace("mPasswordOwner=-1", PhoneBridge.Admin + ":\n    mPasswordOwner=-1");
        Assert.Equal(PhoneManagement.KeepTomorrow, PhoneInspection.Management(policy));
        var resume = PhoneInspection.Read("33", true, "0", Users, Accounts.Replace("Accounts: 0", "Accounts: 2"), policy, PhoneBridge.Package);
        Assert.True(resume.AlreadyOwner && resume.Eligible);
        Assert.False(PhoneInspection.Read("33", true, "0", Users, Accounts, policy, "example.other.vpn").Eligible);
        Assert.Equal(PhoneManagement.Other, PhoneInspection.Management(policy.Replace("User ID: 0", "User ID: 10")));
        Assert.Equal(PhoneManagement.Unknown, PhoneInspection.Management(policy.Replace("User ID: 0", "")));
    }

    [Fact]
    public async Task LeavesIncompatibleAdbServersAlone()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var ct = timeout.Token;
        var bridge = new PhoneBridge("should-not-launch-adb.exe", ((IPEndPoint)listener.LocalEndpoint).Port);
        var attempt = bridge.DevicesAsync(ct);
        using var client = await listener.AcceptTcpClientAsync(ct);
        using var stream = client.GetStream();
        var query = new byte[16];
        await stream.ReadExactlyAsync(query, ct);
        Assert.Equal("000chost:version", Encoding.ASCII.GetString(query));
        await stream.WriteAsync("OKAY00040028"u8.ToArray(), ct);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => attempt);
        Assert.Contains("incompatible", error.Message);
        Assert.Equal(0, await stream.ReadAsync(query, ct));
    }

    [Theory]
    [InlineData(false, true, false, false, "no longer the device owner")]
    [InlineData(true, false, false, false, "downloaded app no longer matches")]
    [InlineData(true, true, true, false, "installed app could not be verified")]
    [InlineData(true, true, true, true, "Android says an account is preventing setup")]
    public async Task StopsSetupAndExplainsWhyEnrollmentFailed(
        bool allowEnrollment, bool officialDownload, bool expectInstall, bool androidRefuses, string reason)
    {
        var commands = new List<string>();
        var official = "official fixture"u8.ToArray();
        var digest = Convert.ToHexString(SHA256.HashData(official));
        var apk = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(apk, officialDownload ? official : "different fixture"u8.ToArray());
            var bridge = new PhoneBridge(Reply, digest);
            var phone = new PhoneDevice("fixture", "Test phone", "device", 8);
            var error = await Assert.ThrowsAnyAsync<InvalidOperationException>(() =>
                bridge.ProvisionAsync(phone, apk, allowEnrollment, null, CancellationToken.None));
            Assert.Contains(reason, error.Message);
            Assert.Equal(expectInstall, commands.Any(c => c.StartsWith("install ")));
            Assert.Equal(androidRefuses, commands.Any(c => c.StartsWith("shell dpm ")));
            Assert.DoesNotContain(commands, c => c.StartsWith("shell am start"));
        }
        finally { File.Delete(apk); }

        Task<AdbReply> Reply(string[] args, CancellationToken ct, int seconds, string? input)
        {
            Assert.Equal(new[] { "-t", "8" }, args[..2]);
            var command = string.Join(' ', args.Skip(2));
            commands.Add(command);
            if (command == "shell dpm set-device-owner --user 0 " + PhoneBridge.Admin + " 2>&1")
                return Task.FromResult(new AdbReply(false, "Not allowed to set the device owner because there are already some accounts on the device."));
            var text = command switch
            {
                "get-serialno" => "fixture",
                "shell getprop ro.build.version.sdk" => "33",
                "shell am get-current-user" => "0",
                "shell pm list users" => Users,
                _ when command.StartsWith("shell dumpsys account |") => Accounts,
                "shell dumpsys device_policy" => Policy,
                "shell settings --user 0 get secure always_on_vpn_app" => "null",
                _ when command.StartsWith("install -r --user 0 ") => "Success",
                "shell pm path --user 0 app.keeptomorrow" => "package:/data/app/fixture/base.apk",
                "shell sha256sum /data/app/fixture/base.apk" => (androidRefuses ? digest : new string('0', 64)) + "  /data/app/fixture/base.apk",
                _ => throw new InvalidOperationException("Unexpected command: " + command)
            };
            return Task.FromResult(new AdbReply(true, text));
        }
    }

    [Theory]
    [InlineData("Failed: Unable to start pairing client.", "cannot connect to 192.168.1.8:37123: Connection refused (10061)", "refused the pairing connection", "small popup")]
    [InlineData("", "cannot connect to 192.168.1.8:37123: A connection attempt failed (10060)", "could not reach your phone", "VPN")]
    [InlineData("Enter pairing code:\nFailed: wrong password", "", "did not accept the pairing request", "Reopen")]
    public async Task ExplainsCommonWifiPairingFailuresAndSuggestsUsb(
        string stdout, string stderr, string expectedMessage, string expectedHint)
    {
        var bridge = new PhoneBridge((_, _, _, _) => Task.FromResult(new AdbReply(false, stdout, stderr)), new string('0', 64));
        var error = await Assert.ThrowsAsync<SetupFailureException>(() =>
            bridge.PairAsync("192.168.1.8:37123", "123456", CancellationToken.None));
        Assert.Contains(expectedMessage, error.Message);
        Assert.Contains(error.Hints, h => h.Contains(expectedHint, StringComparison.OrdinalIgnoreCase));
        Assert.True(error.SuggestUsb);
        Assert.NotNull(error.Detail);
        Assert.DoesNotContain("Enter pairing code:", error.Detail);
    }

    [Fact]
    public void ExplainsInstallAndDeviceOwnerErrors()
    {
        var incompat = PhoneBridge.InstallError(new AdbReply(false, "", "Failure [INSTALL_FAILED_UPDATE_INCOMPATIBLE]"));
        Assert.Contains("incompatible", incompat.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(incompat.Hints, h => h.Contains("Uninstall", StringComparison.OrdinalIgnoreCase));

        var restricted = PhoneBridge.InstallError(new AdbReply(false, "", "Failure [INSTALL_FAILED_USER_RESTRICTED]"));
        Assert.Contains("blocked installing", restricted.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(restricted.Hints, h => h.Contains("Xiaomi", StringComparison.OrdinalIgnoreCase));

        var users = PhoneBridge.DeviceOwnerError(new AdbReply(false, "Not allowed to set the device owner because there are already several users on the device."));
        Assert.Contains("extra user", users.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(users.Hints, h => h.Contains("Guest", StringComparison.OrdinalIgnoreCase));
    }
}
