using System.Security.Cryptography;
using System.Text;
using KeepTomorrow.PhoneSetup;

namespace KeepTomorrow.Tests;

public class PhoneDownloadTests
{
    [Theory]
    [InlineData("release")]
    [InlineData("damaged")]
    [InlineData("short")]
    [InlineData("too long")]
    public async Task ReplacesTheCachedFileOnlyAfterVerifyingTheDownload(string download)
    {
        var folder = Directory.CreateTempSubdirectory("KeepTomorrowTest-");
        try
        {
            var path = Path.Combine(folder.FullName, "app.apk");
            File.WriteAllText(path, "previous");
            var release = "release"u8.ToArray();
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(download));
            var save = SetupDownloads.SaveAsync(stream, path, SHA256.HashData(release), release.Length, default);
            if (download == "release") await save;
            else await Assert.ThrowsAsync<InvalidDataException>(() => save);
            Assert.Equal(download == "release" ? download : "previous", File.ReadAllText(path));
            Assert.Single(folder.GetFiles());
        }
        finally { folder.Delete(true); }
    }
}
