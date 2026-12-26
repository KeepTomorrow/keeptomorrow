using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace KeepTomorrow.Lock;

/// <summary>How the app talks to the service: one JSON line each way over a local named pipe.</summary>
public static class Protocol
{
    public const string PipeName = "KeepTomorrow";
    public const string ServiceName = "KeepTomorrow";

    /// <summary>The admin account the service holds while the PC is locked. The recovery code is its password.</summary>
    public const string AdminAccount = "KeepTomorrowAdmin";

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);
}

/// <summary>
/// Changes that need an unlock (switching categories off, <see cref="Command.Lock"/> while locked, and
/// <see cref="Command.Remove"/>) carry the trusted person's PIN, unless the waiting period is over.
/// Each unlock allows one change, so the app forgets the PIN after it.
/// </summary>
public enum Command
{
    Status,

    /// <summary>Locks the PC. While locked, changes who can unlock it instead, with a new recovery code.</summary>
    Lock,

    /// <summary>Only checks the trusted person's PIN, so the app can offer what an unlock allows.</summary>
    Unlock,

    RequestUnlock,
    CancelUnlock,
    SetCategories,
    SetCustomDomains,

    /// <summary>Lifts the lock.</summary>
    Remove,

    /// <summary>Emails the trusted person the link to confirm again.</summary>
    ResendConfirmEmail,

    /// <summary>Has the service ask our server whether the trusted person confirmed. The app sends it when its window comes to the front.</summary>
    Refresh,
}

/// <summary>
/// <see cref="Pin"/> is the trusted person's PIN that unlocks. <see cref="Mode"/>, <see cref="NewPin"/>,
/// <see cref="Contact"/> (who gets lock emails, or no one) and <see cref="Level"/> are for <see cref="Command.Lock"/>,
/// <see cref="Categories"/> for locking and <see cref="Command.SetCategories"/>.
/// </summary>
public sealed record Request(
    Command Command,
    string? Pin = null,
    UnlockMode? Mode = null,
    string? NewPin = null,
    Category[]? Categories = null,
    Contact? Contact = null,
    RestrictionLevel? Level = null,
    string[]? CustomDomains = null);

/// <summary>
/// <see cref="RecoveryCode"/> comes once, when locking with a trusted person at Strict level, for them to keep.
/// Without a <see cref="Status"/>, the service couldn't be reached.
/// </summary>
public sealed record Response(bool Ok, string? Error = null, LockStatus? Status = null, string? RecoveryCode = null);

/// <summary>
/// <see cref="Ready"/>: the waiting period is over, so one change is allowed without a PIN.
/// <see cref="Missing"/>: protection that isn't in place right now.
/// <see cref="Contact"/> gets lock emails, and <see cref="Trusted"/> says where they stand.
/// </summary>
public sealed record LockStatus(
    bool Locked,
    UnlockMode? Mode = null,
    DateTimeOffset? ReadyAt = null,
    DateTimeOffset? TryAgainAt = null,
    bool Ready = false,
    Category[]? Categories = null,
    string[]? Missing = null,
    Contact? Contact = null,
    Trusted? Trusted = null,
    RestrictionLevel Level = RestrictionLevel.Strict,
    DateTimeOffset? LockedAt = null,
    string[]? CustomDomains = null)
{
    /// <summary>
    /// The categories that have a list on this PC, the only ones the app offers. Builds from the public repo have
    /// none. A status without it means all of them, as before.
    /// </summary>
    public Category[] Available { get; init; } = Enum.GetValues<Category>();

    /// <summary>The switched-on categories that block something. One without a list is ignored.</summary>
    public Category[] On() => [.. (Categories ?? []).Intersect(Available)];
}
