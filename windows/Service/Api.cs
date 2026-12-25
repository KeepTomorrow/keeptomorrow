using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using KeepTomorrow.Lock;

namespace KeepTomorrow.Service;

/// <summary>Our server's device API (server/README.md), the same calls as the Android app makes.</summary>
internal sealed partial class Api(HttpClient http)
{
    /// <summary>This PC at the server, which keeps only a hash of the secret.</summary>
    public sealed record Device(string Id, string Secret);

    /// <summary>The server answered with an error, e.g. 401 when it doesn't know the device (anymore).</summary>
    public sealed class Refused(int code) : IOException($"HTTP {code}")
    {
        public int Code { get; } = code;
    }

    public async Task<Device> RegisterAsync(CancellationToken stop)
    {
        var answer = await SendAsync(HttpMethod.Post, "/api/devices", null, new { platform = "windows", mode = "trusted" }, stop);
        var device = JsonSerializer.Deserialize<Device>(answer, Protocol.Json);
        if (device?.Id is not { } id || !IdPattern().IsMatch(id) || device.Secret is not { } secret || !SecretPattern().IsMatch(secret))
        {
            throw new IOException("Bad answer");
        }
        return device;
    }

    /// <summary>Emails <paramref name="email"/> a link to confirm. <paramref name="name"/> is the user's first name, for the emails after that.</summary>
    public Task SetTrustedAsync(Device device, string email, string? name, CancellationToken stop, string? locale = null) =>
        SendAsync(HttpMethod.Put, device, "/trusted", locale is null ? (object)new { email, name } : new { email, name, locale }, stop);

    public Task CheckInAsync(Device device, CancellationToken stop) => SendAsync(HttpMethod.Post, device, "/check-in", new { }, stop);

    public Task UnlockRequestedAsync(Device device, int days, CancellationToken stop) =>
        SendAsync(HttpMethod.Post, device, "/events", new { type = "unlock_requested", days }, stop);

    public Task UnlockCancelledAsync(Device device, CancellationToken stop) =>
        SendAsync(HttpMethod.Post, device, "/events", new { type = "unlock_cancelled" }, stop);

    /// <summary>Ends the trusted person without an email, as when the lock switches to a waiting period.</summary>
    public Task LeaveAsync(Device device, CancellationToken stop) => SendAsync(HttpMethod.Patch, device, "", new { mode = "waiting" }, stop);

    /// <summary>The lock was removed: a confirmed trusted person gets an email, then the server deletes the device.</summary>
    public Task RemoveAsync(Device device, CancellationToken stop) => SendAsync(HttpMethod.Delete, device, "", null, stop);

    /// <summary>Whether the trusted person confirmed. Null if there's none: they stopped the emails or never confirmed.</summary>
    public async Task<bool?> ConfirmedAsync(Device device, CancellationToken stop)
    {
        using var answer = JsonDocument.Parse(await SendAsync(HttpMethod.Get, device, "", null, stop));
        return answer.RootElement.TryGetProperty("trusted", out var trusted) && trusted.ValueKind == JsonValueKind.Object
            ? trusted.GetProperty("confirmed").GetBoolean()
            : null;
    }

    private Task<string> SendAsync(HttpMethod method, Device device, string path, object? body, CancellationToken stop) =>
        SendAsync(method, $"/api/devices/{device.Id}{path}", device.Secret, body, stop);

    private async Task<string> SendAsync(HttpMethod method, string path, string? secret, object? body, CancellationToken stop)
    {
        using var request = new HttpRequestMessage(method, path);
        if (secret is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret);
        if (body is not null)
        {
            request.Content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(body));
            request.Content.Headers.ContentType = new("application/json");
        }
        using var response = await http.SendAsync(request, stop);
        if (!response.IsSuccessStatusCode) throw new Refused((int)response.StatusCode);
        return await response.Content.ReadAsStringAsync(stop);
    }

    [GeneratedRegex(@"^[0-9a-f-]{36}\z")]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"^[0-9a-f]{64}\z")]
    private static partial Regex SecretPattern();
}
