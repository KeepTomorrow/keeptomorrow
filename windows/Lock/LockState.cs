namespace KeepTomorrow.Lock;

/// <summary>How the lock can be lifted: by a trusted person's PIN, or by the user after a waiting period.</summary>
public enum UnlockMode { TrustedPerson, WaitingPeriod }

/// <summary>
/// Optional extra lists, named like the files in <c>lists/categories/</c> (the same as on Android).
/// Gambling itself is always blocked and isn't a category.
/// </summary>
public enum Category { Crypto, Trading, Skins }

/// <summary>Everything the lock remembers while it's on.</summary>
public sealed class LockState
{
    public UnlockMode Mode { get; set; }
    public Pin.Hash? PinHash { get; set; }
    public int Failures { get; set; }
    public DateTimeOffset WaitUntil { get; set; }
    public DateTimeOffset? UnlockRequestedAt { get; set; }

    /// <summary>The extra categories that are switched on.</summary>
    public Category[] Categories { get; set; } = [];

    /// <summary>The locked Windows account (a SID), and whether it was an admin before.</summary>
    public string User { get; set; } = "";
    public bool UserWasAdmin { get; set; }
}
