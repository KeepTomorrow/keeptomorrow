using System.Security.Cryptography;
using System.Text;
using KeepTomorrow.Service;
using Microsoft.Extensions.Logging.Abstractions;
using Org.BouncyCastle.Math.EC.Rfc8032;

namespace KeepTomorrow.Tests;

/// <summary>Updates from a stand-in for our server, signed with a test key, into a temporary folder. Setups aren't run, only noted.</summary>
public sealed class AppUpdatesTests : IDisposable
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly byte[] Setup = "a setup"u8.ToArray();

    private readonly string folder = Path.Combine(Path.GetTempPath(), "KeepTomorrowTest-" + Guid.NewGuid());
    private readonly byte[] key = RandomNumberGenerator.GetBytes(Ed25519.SecretKeySize);
    private readonly Dictionary<string, byte[]> published = [];
    private readonly List<string> started = [];
    private readonly FakeServer server;

    public AppUpdatesTests() =>
        server = new FakeServer(asked => published.TryGetValue(asked.Path, out var body) ? (200, body) : (404, Array.Empty<byte>()));

    public void Dispose()
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public void ReadsTheManifest()
    {
        var update = AppUpdates.Parse(Encoding.UTF8.GetBytes(Manifest("1.2.3")))!;
        Assert.Equal(new AppUpdates.Update(new Version(1, 2, 3), "KeepTomorrow-1.2.3-setup.exe", Setup.Length, Sha256(Setup)), update);
        Assert.NotNull(Parse(Manifest("1.2.3").Replace("\n", "\r\n")));
        Assert.Null(Parse(Manifest("1.2.3").Replace("windows 1", "windows 2")));
        Assert.Null(Parse(Manifest("1.2.3").Replace("file KeepTomorrow-1.2.3", @"file ..\KeepTomorrow-1.2.3"))); // Only the version's own name.
        Assert.Null(Parse(Manifest("1.2"))); // Not major.minor.patch.
        Assert.Null(Parse(Manifest("1.2.3.4")));
        Assert.Null(Parse(Manifest("1.2.3").Replace($"size {Setup.Length}", "size 0")));
        Assert.Null(Parse(Manifest("1.2.3").Replace(Sha256(Setup), Sha256(Setup).ToUpperInvariant())));
        Assert.Null(Parse(Manifest("1.2.3") + "\nextra line"));
    }

    [Fact]
    public async Task StartsANewerSetupThatChecksOut()
    {
        Publish("1.0.1");
        var setup = await Updates("1.0.0").CheckAsync(None);
        Assert.Equal(Path.Combine(folder, "KeepTomorrow-1.0.1-setup.exe"), setup);
        Assert.Equal([setup!], started);
        Assert.Equal(Setup, File.ReadAllBytes(setup!));
    }

    [Fact]
    public async Task OnceUpToDateDeletesTheSetup()
    {
        Publish("1.0.1");
        await Updates("1.0.0").CheckAsync(None);
        Assert.Null(await Updates("1.0.1").CheckAsync(None)); // The new version runs.
        Assert.Null(await Updates("1.0.2").CheckAsync(None));
        Assert.False(Directory.Exists(folder));
        Assert.Single(started);
    }

    [Fact]
    public async Task RefusesWhatDoesntCheckOut()
    {
        Publish("1.0.1");
        published["/windows/v1/manifest.sig"] = TestData.Sign(key, "keeptomorrow-windows 1\n"u8.ToArray());
        await Assert.ThrowsAsync<InvalidDataException>(() => Updates("1.0.0").CheckAsync(None));

        published["/windows/v1/manifest.sig"] = TestData.Sign(key, published["/windows/v1/manifest"]);
        published["/windows/v1/KeepTomorrow-1.0.1-setup.exe"] = "A setup"u8.ToArray();
        await Assert.ThrowsAsync<InvalidDataException>(() => Updates("1.0.0").CheckAsync(None));
        Assert.Empty(started);

        Publish("1.0.1");
        Assert.NotNull(await Updates("1.0.0").CheckAsync(None)); // A broken download doesn't count as tried.
    }

    [Fact]
    public async Task TriesAFailedSetupAgainADayLater()
    {
        Publish("1.0.1");
        var updates = Updates("1.0.0");
        var setup = await updates.CheckAsync(None);
        Assert.Null(await updates.CheckAsync(None)); // The setup failed and put 1.0.0 back, which checks again at once.
        File.SetLastWriteTimeUtc(setup!, DateTime.UtcNow.AddHours(-25));
        Assert.Equal(setup, await updates.CheckAsync(None));
        Assert.Equal(2, started.Count);
    }

    private AppUpdates Updates(string running) =>
        new(server.Client(), folder, Version.Parse(running), TestData.PublicKey(key), started.Add, NullLogger<AppUpdates>.Instance);

    private void Publish(string version)
    {
        var manifest = Encoding.UTF8.GetBytes(Manifest(version));
        published["/windows/v1/manifest"] = manifest;
        published["/windows/v1/manifest.sig"] = TestData.Sign(key, manifest);
        published[$"/windows/v1/KeepTomorrow-{version}-setup.exe"] = Setup;
    }

    private static string Manifest(string version) => $"""
        keeptomorrow-windows 1
        version {version}
        file KeepTomorrow-{version}-setup.exe
        size {Setup.Length}
        sha256 {Sha256(Setup)}
        """;

    private static AppUpdates.Update? Parse(string text) => AppUpdates.Parse(Encoding.UTF8.GetBytes(text));

    private static string Sha256(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
