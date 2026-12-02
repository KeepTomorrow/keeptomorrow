using System.Security.Cryptography;
using System.Text;
using KeepTomorrow.Service;
using Microsoft.Extensions.Logging.Abstractions;
using Org.BouncyCastle.Math.EC.Rfc8032;

namespace KeepTomorrow.Tests;

/// <summary>List updates from a stand-in for our server, signed with a test key, in a temporary folder.</summary>
public sealed class ListsTests : IDisposable
{
    private static readonly CancellationToken None = CancellationToken.None;

    private static readonly string Manifest = $"""
        keeptomorrow-lists 1
        version 202612010400
        {new string('a', 64)} 123 blocklist/hagezi-gambling.txt
        {new string('b', 64)} 45 categories/crypto.hashes
        """;

    private readonly string root = Directory.CreateTempSubdirectory("KeepTomorrowTest-").FullName;
    private readonly byte[] key = RandomNumberGenerator.GetBytes(Ed25519.SecretKeySize);
    private readonly Dictionary<string, byte[]> published = [];
    private readonly FakeServer server;
    private readonly Lists lists;

    public ListsTests()
    {
        server = new FakeServer(asked => published.TryGetValue(asked.Path, out var body) ? (200, body) : (404, Array.Empty<byte>()));
        lists = new Lists(Bundled, Folder, server.Client(), PublicKey(key));
        Write(Path.Combine(Bundled, "blocklist", "gambling.txt"), "bundled.example");
        Write(Path.Combine(Bundled, "categories", "crypto.txt"), "old-crypto.example");
        Write(Path.Combine(Bundled, "categories", "skins.txt"), "skins.example");
        Write(Path.Combine(Bundled, "lists.version"), "100");
        Directory.CreateDirectory(Folder);
    }

    private string Bundled => Path.Combine(root, "bundled");

    private string Folder => Path.Combine(root, "service");

    private string Downloaded => Path.Combine(Folder, "lists");

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public void AcceptsOnlyTheRightSignature()
    {
        var message = Encoding.UTF8.GetBytes(Manifest);
        var signature = Sign(message);
        Assert.True(Lists.Verify(message, signature, PublicKey(key)));
        Assert.False(Lists.Verify([.. message, (byte)'\n'], signature, PublicKey(key)));
        Assert.False(Lists.Verify(message, signature, PublicKey(RandomNumberGenerator.GetBytes(Ed25519.SecretKeySize))));
        Assert.False(Lists.Verify(message, signature[..63], PublicKey(key)));
    }

    [Fact]
    public void ReadsTheManifest()
    {
        var parsed = Parse(Manifest)!;
        Assert.Equal(202612010400, parsed.Version);
        Assert.Equal(["blocklist/hagezi-gambling.txt", "categories/crypto.hashes"], parsed.Entries.Select(entry => entry.Path));
        Assert.Equal(123, parsed.Entries[0].Size);
    }

    [Theory]
    [InlineData("../files/x.txt")]
    [InlineData("blocklist/../x.txt")]
    [InlineData(@"blocklist\x.txt")]
    [InlineData("blocklist/x.exe")]
    [InlineData("other/x.txt")]
    [InlineData("blocklist/X.txt")]
    [InlineData("blocklist/hagezi-gambling.txt")] // Twice.
    public void RefusesUnsafePaths(string path) => Assert.Null(Parse(Manifest.Replace("categories/crypto.hashes", path)));

    [Fact]
    public void RefusesBrokenManifests()
    {
        Assert.Null(Parse(Manifest.Replace("keeptomorrow-lists 1", "keeptomorrow-lists 2")));
        Assert.Null(Parse(Manifest.Replace(" 45 ", " 0 ")));
        Assert.Null(Parse(Manifest.Replace(" 45 ", " -45 ")));
        Assert.Null(Parse(Manifest.Replace(new string('b', 64), new string('b', 63))));
        Assert.Null(Parse(string.Join('\n', Manifest.Split('\n')[..2])));
    }

    [Fact]
    public async Task InstallsNewerListsAndReusesUnchangedFiles()
    {
        var updates = 0;
        lists.Updated += () => updates++;
        Publish(200, ("blocklist/gambling.txt", "downloaded.example"), ("categories/crypto.txt", "crypto.example"));
        Assert.True(await lists.UpdateAsync(None));
        Assert.Equal(1, updates);
        var blocklist = lists.Load([Category.Crypto, Category.Skins]);
        Assert.True(blocklist.IsBlocked("downloaded.example"));
        Assert.True(blocklist.IsBlocked("crypto.example"));
        Assert.False(blocklist.IsBlocked("old-crypto.example"));
        Assert.True(blocklist.IsBlocked("skins.example")); // Not in the download, so from the lists the service came with.
        Assert.False(blocklist.IsBlocked("bundled.example"));
        Assert.False(await lists.UpdateAsync(None)); // Nothing newer.

        Publish(300, ("blocklist/gambling.txt", "downloaded.example"), ("categories/crypto.txt", "crypto2.example"));
        server.Requests.Clear();
        Assert.True(await lists.UpdateAsync(None));
        Assert.Equal(["GET /lists/v1/manifest", "GET /lists/v1/manifest.sig", $"GET /lists/v1/{Sha256("crypto2.example")}"], server.Calls);
        Assert.True(lists.Load([Category.Crypto]).IsBlocked("crypto2.example"));
        Assert.Equal(2, updates);
    }

    [Fact]
    public async Task KeepsItsListsWhenAnUpdateIsBad()
    {
        Publish(200, ("blocklist/gambling.txt", "downloaded.example"));
        await lists.UpdateAsync(None);

        Publish(300, ("blocklist/gambling.txt", "newer.example"));
        published["/lists/v1/manifest.sig"] = Sign("keeptomorrow-lists 1\nversion 300\n"u8.ToArray());
        await Assert.ThrowsAsync<InvalidDataException>(() => lists.UpdateAsync(None));

        Publish(300, ("blocklist/gambling.txt", "newer.example"));
        published[$"/lists/v1/{Sha256("newer.example")}"] = "never.example"u8.ToArray(); // The right size, but not the file.
        await Assert.ThrowsAsync<InvalidDataException>(() => lists.UpdateAsync(None));

        Assert.True(lists.Load([]).IsBlocked("downloaded.example"));
        Assert.Equal(200, lists.Installed(Downloaded)?.Version);
    }

    [Fact]
    public async Task UsesOnlyCompleteSetsThatCheckOut()
    {
        Publish(200, ("blocklist/gambling.txt", "downloaded.example"));
        await lists.UpdateAsync(None);
        Assert.Equal(200, lists.Installed(Downloaded)?.Version);
        Assert.Null(new Lists(Bundled, Folder, server.Client(), PublicKey(RandomNumberGenerator.GetBytes(32))).Installed(Downloaded));

        var file = Path.Combine(Downloaded, "blocklist", "gambling.txt");
        File.WriteAllText(file, "allowed.example.xx"); // Changed, at the same size.
        Assert.Null(lists.Installed(Downloaded));
        Assert.True(lists.Load([]).IsBlocked("bundled.example")); // Back to the lists the service came with.
        File.Delete(file); // E.g. by a swap that was cut short.
        Assert.Null(lists.Installed(Downloaded));
    }

    [Fact]
    public async Task UsesWhicheverListsAreNewer()
    {
        Publish(200, ("blocklist/gambling.txt", "downloaded.example"));
        await lists.UpdateAsync(None);
        Write(Path.Combine(Bundled, "lists.version"), "250"); // An app update brought newer lists.
        Assert.True(lists.Load([]).IsBlocked("bundled.example"));
        Assert.False(lists.Load([]).IsBlocked("downloaded.example"));
        Assert.False(await lists.UpdateAsync(None));
    }

    [Fact]
    public async Task OffersOnlyTheCategoriesThatCameWithTheService()
    {
        Publish(200, ("blocklist/gambling.txt", "downloaded.example"), ("categories/trading.txt", "trading.example"));
        await lists.UpdateAsync(None);
        Assert.Equal([Category.Crypto, Category.Skins], lists.Available()); // Like on Android, a download adds none.
        Assert.False(lists.Load([Category.Trading]).IsBlocked("trading.example"));
    }

    [Fact]
    public async Task ABuildFromThePublicRepoOffersNoCategoriesAndIgnoresThem()
    {
        Directory.Delete(Path.Combine(Bundled, "categories"), recursive: true); // Our own lists aren't public.
        Publish(200, ("blocklist/gambling.txt", "downloaded.example"), ("categories/crypto.txt", "crypto.example"));
        await lists.UpdateAsync(None);
        Assert.Empty(lists.Available());
        var all = lists.Load(Enum.GetValues<Category>()); // Switched on, they add nothing.
        Assert.Equal(lists.Load([]).Count, all.Count);
        Assert.False(all.IsBlocked("crypto.example"));
    }

    [Fact]
    public void TellsTheAppWhichCategoriesHaveAList()
    {
        var store = new LockStore(Folder);
        var windowsLock = new WindowsLock(store, new Alerts(store, new Api(new HttpClient())), lists, NullLogger<WindowsLock>.Instance);
        Assert.Equal([Category.Crypto, Category.Skins], windowsLock.Handle(new Request(Command.Status), "").Status!.Available);
    }

    /// <summary>Publishes a signed set on the stand-in server, like scripts/publish-lists.sh.</summary>
    private void Publish(long version, params (string Path, string Text)[] files)
    {
        var manifest = new StringBuilder($"keeptomorrow-lists 1\nversion {version}\n");
        foreach (var (path, text) in files)
        {
            published[$"/lists/v1/{Sha256(text)}"] = Encoding.UTF8.GetBytes(text);
            manifest.Append($"{Sha256(text)} {text.Length} {path}\n");
        }
        published["/lists/v1/manifest"] = Encoding.UTF8.GetBytes(manifest.ToString());
        published["/lists/v1/manifest.sig"] = Sign(published["/lists/v1/manifest"]);
    }

    private byte[] Sign(byte[] message)
    {
        var signature = new byte[Ed25519.SignatureSize];
        Ed25519.Sign(key, 0, message, 0, message.Length, signature, 0);
        return signature;
    }

    private static byte[] PublicKey(byte[] privateKey)
    {
        var publicKey = new byte[Ed25519.PublicKeySize];
        Ed25519.GeneratePublicKey(privateKey, 0, publicKey, 0);
        return publicKey;
    }

    private static Lists.Manifest? Parse(string text) => Lists.Parse(Encoding.UTF8.GetBytes(text));

    private static string Sha256(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
}
