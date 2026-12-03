using System.Net;
using System.Security.Cryptography;

namespace KeepTomorrow.Service;

/// <summary>Downloads from our server, checked by size and SHA-256. A stalled download ends after 10 minutes.</summary>
internal static class Download
{
    private static readonly TimeSpan MaxTime = TimeSpan.FromMinutes(10);

    /// <summary>A small file, such as a manifest, of at most <paramref name="limit"/> bytes.</summary>
    public static async Task<byte[]> BytesAsync(HttpClient http, string path, int limit, CancellationToken stop)
    {
        using var bytes = new MemoryStream();
        await GetAsync(http, path, (input, token) => CopyAsync(input, bytes, limit, token), stop);
        return bytes.ToArray();
    }

    /// <summary>Saves <paramref name="path"/> as <paramref name="target"/> if it has the expected size and SHA-256.</summary>
    public static Task FileAsync(HttpClient http, string path, string target, long size, string sha256, CancellationToken stop) =>
        GetAsync(http, path, (input, token) => SaveAsync(input, target, size, sha256, token), stop);

    /// <summary>Writes <paramref name="input"/> to <paramref name="target"/> and checks its size and SHA-256. Flushed, so a power cut right after can't leave an empty file.</summary>
    public static async Task SaveAsync(Stream input, string target, long size, string sha256, CancellationToken stop)
    {
        string actual;
        await using (var output = new FileStream(target, FileMode.Create, FileAccess.Write))
        {
            actual = await CopyAsync(input, output, size, stop);
            output.Flush(flushToDisk: true);
        }
        if (new FileInfo(target).Length != size || actual != sha256) throw new InvalidDataException($"Corrupt: {target}");
    }

    private static async Task GetAsync(HttpClient http, string path, Func<Stream, CancellationToken, Task> read, CancellationToken stop)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(MaxTime);
        using var response = await http.GetAsync(path, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        if (response.StatusCode != HttpStatusCode.OK) throw new HttpRequestException($"HTTP {(int)response.StatusCode}: {path}");
        await read(await response.Content.ReadAsStreamAsync(timeout.Token), timeout.Token);
    }

    /// <summary>Copies at most <paramref name="limit"/> bytes and returns their SHA-256.</summary>
    private static async Task<string> CopyAsync(Stream input, Stream output, long limit, CancellationToken stop)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[1 << 16];
        long size = 0;
        int n;
        while ((n = await input.ReadAsync(buffer, stop)) > 0)
        {
            if ((size += n) > limit) throw new InvalidDataException("Too large");
            hash.AppendData(buffer, 0, n);
            await output.WriteAsync(buffer.AsMemory(0, n), stop);
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
}
