namespace KeepTomorrow.Lock;

/// <summary>How the lock can be lifted: by a trusted person's PIN, or by the user after a waiting period.</summary>
public enum UnlockMode { TrustedPerson, WaitingPeriod }

/// <summary>How strict protection is, from a filter you can switch off to a full system lock.</summary>
public enum RestrictionLevel { Light, Standard, Strict }

/// <summary>What each restriction level enforces on Windows.</summary>
public static class Levels
{
    /// <summary>True when loosening or removing protection requires a PIN or waiting period.</summary>
    public static bool RequiresUnlock(RestrictionLevel level) => level >= RestrictionLevel.Standard;

    /// <summary>True when firewall DNS blocks, browser proxy policies and bypass-app closing run.</summary>
    public static bool BlocksBypasses(RestrictionLevel level) => level >= RestrictionLevel.Standard;

    /// <summary>True when the Windows account becomes a standard user and KeepTomorrow holds admin.</summary>
    public static bool LocksAdminAccount(RestrictionLevel level) => level == RestrictionLevel.Strict;
}

/// <summary>
/// Optional extra lists, named like the files in <c>lists/categories/</c> (the same as on Android).
/// Gambling itself is always blocked and isn't a category.
/// </summary>
public enum Category { Crypto, Trading, Skins }

/// <summary>Everything the lock remembers while it's on.</summary>
public sealed class LockState
{
    /// <summary>Defaults to <see cref="RestrictionLevel.Strict"/> so older lock files keep full protection.</summary>
    public RestrictionLevel Level { get; set; } = RestrictionLevel.Strict;
    public UnlockMode Mode { get; set; }
    public Pin.Hash? PinHash { get; set; }
    public int Failures { get; set; }
    public DateTimeOffset WaitUntil { get; set; }
    public DateTimeOffset? UnlockRequestedAt { get; set; }

    /// <summary>The extra categories that are switched on.</summary>
    public Category[] Categories { get; set; } = [];

    /// <summary>When protection started locally (null for older lock files). Never sent to any server.</summary>
    public DateTimeOffset? LockedAt { get; set; }

    /// <summary>User-added custom blocked domains stored only on this PC.</summary>
    public string[] CustomDomains { get; set; } = [];

    /// <summary>The locked Windows account (a SID), and whether it was an admin before.</summary>
    public string User { get; set; } = "";
    public bool UserWasAdmin { get; set; }
}
