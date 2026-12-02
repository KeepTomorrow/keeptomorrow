using System.Security.Cryptography;

namespace KeepTomorrow.Lock;

/// <summary>The trusted person's PIN, stored only as a slow salted hash. Same rules as Android.</summary>
public static class Pin
{
    public const int MinLength = 4;
    private const int Iterations = 120_000;
    private const int FreeTries = 3;
    private static readonly TimeSpan FirstWait = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan MaxWait = TimeSpan.FromDays(1);

    public sealed record Hash(byte[] Salt, byte[] Value, int Iterations);

    public static bool IsValid(string pin) => pin.Length >= MinLength && pin.All(char.IsAsciiDigit);

    public static Hash Create(string pin)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        return new Hash(salt, Derive(pin, salt, Iterations), Iterations);
    }

    public static bool Matches(string pin, Hash stored) =>
        CryptographicOperations.FixedTimeEquals(Derive(pin, stored.Salt, stored.Iterations), stored.Value);

    /// <summary>Wait before the next try: none after 1 or 2 wrong tries, then 30 s doubling up to a day.</summary>
    public static TimeSpan WaitAfter(int failures) => failures < FreeTries
        ? TimeSpan.Zero
        : TimeSpan.FromTicks(Math.Min(FirstWait.Ticks << Math.Min(failures - FreeTries, 12), MaxWait.Ticks));

    private static byte[] Derive(string pin, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(pin, salt, iterations, HashAlgorithmName.SHA256, 32);
}
