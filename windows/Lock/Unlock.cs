namespace KeepTomorrow.Lock;

/// <summary>The rules for lifting the lock. Same as Android. Callers save the state afterwards.</summary>
public static class Unlock
{
    /// <summary>Days a finished waiting period stays open before the request lapses.</summary>
    public const int OpenDays = 2;
    private static readonly TimeSpan UseWithin = TimeSpan.FromDays(OpenDays);

    public enum PinResult { Ok, Wrong, TryLater }

    /// <summary>
    /// Days from an unlock request until the lock opens. Without a trusted person that's the
    /// normal way out; with one it's only an escape for when they can't be reached.
    /// </summary>
    public static int WaitingDays(UnlockMode mode) => mode == UnlockMode.TrustedPerson ? 30 : 7;

    public static PinResult TryPin(LockState state, string pin, DateTimeOffset now)
    {
        if (state.WaitUntil > now) return PinResult.TryLater;
        if (state.PinHash is null) return PinResult.Wrong;
        if (Pin.Matches(pin, state.PinHash))
        {
            state.Failures = 0;
            state.WaitUntil = default;
            return PinResult.Ok;
        }
        state.Failures++;
        state.WaitUntil = now + Pin.WaitAfter(state.Failures);
        return PinResult.Wrong;
    }

    /// <summary>Starts the waiting period. Asking again doesn't restart it.</summary>
    public static void Request(LockState state, DateTimeOffset now) => state.UnlockRequestedAt ??= now;

    public static void CancelRequest(LockState state) => state.UnlockRequestedAt = null;

    public static DateTimeOffset? ReadyAt(LockState state) =>
        state.UnlockRequestedAt + TimeSpan.FromDays(WaitingDays(state.Mode));

    /// <summary>Never while <paramref name="now"/> is unknown.</summary>
    public static bool IsReady(LockState state, DateTimeOffset? now) =>
        ReadyAt(state) is { } at && now >= at && now < at + UseWithin;

    public static bool HasLapsed(LockState state, DateTimeOffset? now) =>
        ReadyAt(state) is { } at && now >= at + UseWithin;

    /// <summary>Switching a category on is instant; switching one off needs an unlock, so blocking can't be undone on impulse.</summary>
    public static bool IsNeededFor(IEnumerable<Category> current, IEnumerable<Category> wanted) => current.Except(wanted).Any();

    /// <summary>Adding custom domains is instant; removing one needs an unlock at Standard or Strict.</summary>
    public static bool IsNeededForDomains(IEnumerable<string> current, IEnumerable<string> wanted) =>
        current.Except(wanted, StringComparer.Ordinal).Any();

    /// <summary>True when moving to a stricter restriction level.</summary>
    public static bool IsUpgrade(RestrictionLevel current, RestrictionLevel wanted) => wanted > current;

    /// <summary>True when moving to a lighter restriction level.</summary>
    public static bool IsDowngrade(RestrictionLevel current, RestrictionLevel wanted) => wanted < current;

    /// <summary>
    /// True when <paramref name="request"/> only tightens the restriction level without changing who can unlock it.
    /// </summary>
    public static bool IsPureUpgrade(LockState state, Request request) =>
        request.Command == Command.Lock
        && request.Level is { } next
        && IsUpgrade(state.Level, next)
        && request.Mode is null
        && request.NewPin is null
        && request.Contact is null;

    public enum Approval { NotNeeded, Approved, NeedsUnlock, WrongPin, TryLater }

    /// <summary>
    /// Whether a change to a locked PC may go ahead: with the trusted person's PIN or, without one, after a
    /// finished waiting period. Light level needs no unlock, and upgrading to a stricter level without changing
    /// who can unlock it is always allowed. Each approval allows one change, so it ends the unlock request.
    /// </summary>
    /// <param name="now">This PC's time, for the wait after wrong PINs.</param>
    /// <param name="waitNow">The time the waiting period counts by, or null if it isn't known.</param>
    public static Approval Approve(LockState state, Request request, DateTimeOffset now, DateTimeOffset? waitNow)
    {
        if (!Levels.RequiresUnlock(state.Level)) return Approval.NotNeeded;
        if (request.Command == Command.SetCategories && !IsNeededFor(state.Categories, request.Categories ?? [])) return Approval.NotNeeded;
        if (request.Command == Command.SetCustomDomains && !IsNeededForDomains(state.CustomDomains, CustomDomains.NormalizeAll(request.CustomDomains))) return Approval.NotNeeded;
        if (IsPureUpgrade(state, request)) return Approval.NotNeeded;
        var approval = request.Pin is null ? (IsReady(state, waitNow) ? Approval.Approved : Approval.NeedsUnlock)
            : TryPin(state, request.Pin, now) switch
            {
                PinResult.Ok => Approval.Approved,
                PinResult.TryLater => Approval.TryLater,
                _ => Approval.WrongPin,
            };
        if (approval == Approval.Approved) CancelRequest(state);
        return approval;
    }
}
