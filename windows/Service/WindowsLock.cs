using System.Security.Cryptography;
using System.Text.Json;
using KeepTomorrow.Lock;
using Microsoft.Extensions.Logging;

namespace KeepTomorrow.Service;

/// <summary>
/// The lock on Windows. The locked user becomes a standard user, and the only admin account left is
/// ours. Its password, the recovery code, goes only to the trusted person, if there is one.
/// Waiting periods count by our server's clock (<see cref="ServerClock"/>), the PIN's waits by this PC's.
/// </summary>
internal sealed class WindowsLock
{
    internal sealed record HostOps(
        Func<string, List<string>> OtherAdmins,
        Func<string, bool> IsAdmin,
        Action<string, bool> SetAdmin,
        Action<string> CreateAdmin,
        Action DeleteAdmin,
        Action<string, int> ArmSafetyNet,
        Action DisarmSafetyNet,
        Func<RestrictionLevel, string[]> MissingProtection);

    private const string WrongPin = "Wrong PIN.";
    private const string TooManyTries = "Too many wrong tries.";
    private const string NoServerTime = "Starting the wait needs the internet, to check the date. Please connect and try again.";

    private readonly LockStore store;
    private readonly Alerts alerts;
    private readonly Lists lists;
    private readonly ServerClock clock;
    private readonly ILogger<WindowsLock> log;
    private readonly HostOps host;
    private readonly object gate = new();
    private Action<IReadOnlyList<Category>, IReadOnlyList<string>>? filterChanged;
    private DateTimeOffset askedTime;

    public WindowsLock(LockStore store, Alerts alerts, Lists lists, SafetyNet safetyNet, ServerClock clock, ILogger<WindowsLock> log)
        : this(store, alerts, lists, clock, log, new HostOps(
            Accounts.OtherAdmins, Accounts.IsAdmin, Accounts.SetAdmin, Accounts.CreateAdmin, Accounts.DeleteAdmin,
            safetyNet.Arm, safetyNet.Disarm, Protection.Missing))
    {
    }

    internal WindowsLock(LockStore store, Alerts alerts, Lists lists, ServerClock clock, ILogger<WindowsLock> log, HostOps host)
    {
        this.store = store;
        this.alerts = alerts;
        this.lists = lists;
        this.clock = clock;
        this.log = log;
        this.host = host;
    }

    /// <summary>Raised when the active restriction level changes, so protection rules update right away.</summary>
    public event Action<RestrictionLevel>? LevelChanged;

    public Response Handle(Request request, string callerSid)
    {
        lock (gate)
        {
            var now = DateTimeOffset.UtcNow;
            var state = store.Load();
            AskTimeIfNeeded(state, request.Command, now);
            var requested = state?.UnlockRequestedAt;
            if (state is not null && Unlock.HasLapsed(state, clock.Now()))
            {
                Unlock.CancelRequest(state);
                store.Save(state);
            }
            var response = request.Command switch
            {
                Command.Status => Ok(state, now),
                Command.Refresh => Refresh(state, now),
                Command.Lock when InvalidLockRequest(state, request) is { } error => Fail(error, state, now),
                Command.Lock when state is null => Lock(null, request, callerSid, now),
                _ when state is null => Fail("Not locked.", state, now),
                Command.Unlock => TryPin(state, request.Pin ?? "", now),
                Command.RequestUnlock => RequestUnlock(state, now),
                Command.CancelUnlock => Update(state, Unlock.CancelRequest, now),
                Command.ResendConfirmEmail => Resend(state, now),
                Command.SetCustomDomains when CustomDomains.NormalizeAll(request.CustomDomains).Length > CustomDomains.MaxCount
                    => Fail("Too many custom sites.", state, now),
                Command.SetCategories or Command.SetCustomDomains or Command.Lock or Command.Remove => Change(state, request, now),
                _ => Fail("Unknown command.", state, now),
            };
            if (store.Load()?.UnlockRequestedAt != requested) alerts.LockChanged(); // The trusted person hears about it.
            return response;
        }
    }

    /// <summary>The lock as it is now, or null if the PC isn't locked.</summary>
    public LockState? State()
    {
        lock (gate) return store.Load();
    }

    /// <summary>The level whose system protection rules should be enforced right now.</summary>
    public RestrictionLevel EffectiveLevel()
    {
        try
        {
            return State()?.Level ?? RestrictionLevel.Strict;
        }
        catch (JsonException)
        {
            return RestrictionLevel.Strict;
        }
    }

    private static bool KeepsUnlock(LockState? old, Request request, RestrictionLevel targetLevel) =>
        old is not null && Levels.RequiresUnlock(old.Level) && Levels.RequiresUnlock(targetLevel)
        && request.Mode is null && request.NewPin is null && request.Contact is null;

    private static string? InvalidLockRequest(LockState? old, Request request)
    {
        var targetLevel = request.Level ?? old?.Level ?? RestrictionLevel.Strict;
        if (!Levels.RequiresUnlock(targetLevel) || KeepsUnlock(old, request, targetLevel)) return null;
        if (request.Mode != UnlockMode.WaitingPeriod && !Pin.IsValid(request.NewPin ?? ""))
            return $"The PIN needs at least {Pin.MinLength} digits.";
        if (request.Contact?.IsValid() == false)
            return "That email address or first name can't be used.";
        return null;
    }

    /// <summary>
    /// Asks our server for the time if it isn't known yet but a waiting period needs it: before a new request starts
    /// one, and in the background, at most once a minute, while one runs.
    /// </summary>
    private void AskTimeIfNeeded(LockState? state, Command command, DateTimeOffset now)
    {
        if (clock.Now() is not null || state is null) return;
        if (command == Command.RequestUnlock) clock.AskAsync().GetAwaiter().GetResult();
        else if (state.UnlockRequestedAt is not null && now - askedTime > TimeSpan.FromMinutes(1))
        {
            askedTime = now;
            _ = clock.AskAsync();
        }
    }

    /// <summary>Calls <paramref name="apply"/> with the extra categories now, and again whenever they change.</summary>
    public void WatchCategories(Action<IReadOnlyList<Category>> apply) => WatchFilter((categories, _) => apply(categories));

    /// <summary>Calls <paramref name="apply"/> with the active categories and custom domains now, and again whenever they change.</summary>
    public void WatchFilter(Action<IReadOnlyList<Category>, IReadOnlyList<string>> apply)
    {
        lock (gate)
        {
            var (categories, customDomains) = FilterState();
            apply(categories, customDomains);
            filterChanged += apply;
        }
    }

    /// <summary>
    /// A damaged lock file mustn't stop the filter. It then blocks every category (switching one off needs an
    /// unlock), and the lock stays as it is: every request fails until the file is fixed.
    /// </summary>
    private (IReadOnlyList<Category>, IReadOnlyList<string>) FilterState()
    {
        try
        {
            var state = store.Load();
            return (state?.Categories ?? [], state?.CustomDomains ?? []);
        }
        catch (JsonException e)
        {
            log.LogError(e, "The lock file can't be read");
            return (Enum.GetValues<Category>(), []);
        }
    }

    /// <summary>
    /// For uninstalling: gives the user their admin rights back if the PC is locked. False if the lock file is
    /// damaged: the accounts then stay as they are, and uninstalling still removes everything else.
    /// </summary>
    public bool RemoveIfLocked()
    {
        lock (gate)
        {
            try
            {
                if (store.Load() is { } state) Remove(state, DateTimeOffset.UtcNow);
                return true;
            }
            catch (JsonException)
            {
                return false;
            }
        }
    }

    /// <summary>A change to the lock, if <see cref="Unlock.Approve"/> allows it. The change saves the state.</summary>
    private Response Change(LockState state, Request request, DateTimeOffset now)
    {
        var approval = Unlock.Approve(state, request, now, clock.Now());
        if (approval is Unlock.Approval.WrongPin or Unlock.Approval.TryLater) store.Save(state); // Wrong tries count.
        return approval switch
        {
            Unlock.Approval.NeedsUnlock => Fail("This needs an unlock first.", state, now),
            Unlock.Approval.WrongPin => Fail(WrongPin, state, now),
            Unlock.Approval.TryLater => Fail(TooManyTries, state, now),
            _ => request.Command switch
            {
                Command.SetCategories => SetCategories(state, request, now),
                Command.SetCustomDomains => SetCustomDomains(state, request, now),
                Command.Lock => Lock(state, request, state.User, now),
                _ => Remove(state, now),
            },
        };
    }

    /// <summary>
    /// Locks the PC at the chosen restriction level, or changes the level or unlock rules of an existing lock
    /// (<paramref name="old"/>) while keeping its categories. Entering Strict takes admin rights and gives
    /// our admin account a new password; leaving Strict restores admin rights and disarms the safety net.
    /// </summary>
    private Response Lock(LockState? old, Request request, string user, DateTimeOffset now)
    {
        var level = request.Level ?? old?.Level ?? RestrictionLevel.Strict;
        var wasStrict = old is not null && Levels.LocksAdminAccount(old.Level);
        var willBeStrict = Levels.LocksAdminAccount(level);
        var keepUnlock = KeepsUnlock(old, request, level);
        var targetUser = old?.User ?? user;

        if (willBeStrict && !wasStrict && host.OtherAdmins(targetUser) is { Count: > 0 } others)
        {
            return Fail($"Make these accounts standard users first: {string.Join(", ", others)}.", old, now);
        }

        LockState state;
        var lockedAt = old?.LockedAt ?? now;
        var customDomains = old?.CustomDomains ?? [];
        if (!Levels.RequiresUnlock(level))
        {
            state = new LockState
            {
                Level = level,
                Mode = UnlockMode.WaitingPeriod,
                Categories = old?.Categories ?? Sorted(request.Categories),
                LockedAt = lockedAt,
                CustomDomains = customDomains,
                User = targetUser,
            };
        }
        else if (keepUnlock)
        {
            state = new LockState
            {
                Level = level,
                Mode = old!.Mode,
                PinHash = old.PinHash,
                Failures = old.Failures,
                WaitUntil = old.WaitUntil,
                UnlockRequestedAt = old.UnlockRequestedAt,
                Categories = old.Categories,
                LockedAt = lockedAt,
                CustomDomains = customDomains,
                User = targetUser,
                UserWasAdmin = wasStrict ? old.UserWasAdmin : (willBeStrict && host.IsAdmin(targetUser)),
            };
        }
        else
        {
            var mode = request.Mode ?? UnlockMode.TrustedPerson;
            state = new LockState
            {
                Level = level,
                Mode = mode,
                PinHash = mode == UnlockMode.TrustedPerson ? Pin.Create(request.NewPin!) : null,
                Categories = old?.Categories ?? Sorted(request.Categories),
                LockedAt = lockedAt,
                CustomDomains = customDomains,
                User = targetUser,
                UserWasAdmin = wasStrict ? old!.UserWasAdmin : (willBeStrict && host.IsAdmin(targetUser)),
            };
        }

        string? recoveryCode = null;
        if (willBeStrict)
        {
            var password = NewRecoveryCode();
            host.CreateAdmin(password); // Before taking the user's rights, so there's always an admin.
            store.SavePassword(password);
            store.Save(state);
            try
            {
                host.ArmSafetyNet(targetUser, Unlock.WaitingDays(state.Mode));
                if (!wasStrict) host.SetAdmin(targetUser, false);
            }
            catch when (!wasStrict)
            {
                if (state.UserWasAdmin) host.SetAdmin(targetUser, true);
                host.DeleteAdmin();
                host.DisarmSafetyNet();
                store.ClearPassword();
                if (old is not null) store.Save(old);
                else store.Clear();
                throw;
            }
            if (state.Mode == UnlockMode.TrustedPerson) recoveryCode = password;
        }
        else
        {
            store.Save(state);
            if (wasStrict)
            {
                if (old!.UserWasAdmin) host.SetAdmin(targetUser, true);
                host.DeleteAdmin();
                host.DisarmSafetyNet();
                store.ClearPassword();
            }
        }

        if (old is null) filterChanged?.Invoke(state.Categories, state.CustomDomains);
        if (old?.Level != state.Level) LevelChanged?.Invoke(state.Level);
        if (!Levels.RequiresUnlock(level))
        {
            if (old is not null && Levels.RequiresUnlock(old.Level)) alerts.Removed();
            else alerts.Choose(null);
        }
        else if (!keepUnlock)
        {
            alerts.Choose(state.Mode == UnlockMode.TrustedPerson ? request.Contact : null); // A waiting period emails no one.
        }
        return new Response(true, Status: StatusOf(state, now), RecoveryCode: recoveryCode);
    }

    /// <summary>The trusted person may have confirmed since the last check-in, so the app coming to the front asks the server.</summary>
    private Response Refresh(LockState? state, DateTimeOffset now)
    {
        alerts.Refresh();
        return Ok(state, now);
    }

    /// <summary>The wait starts by our server's clock, or this PC's if that's later, so neither clock running behind can shorten it.</summary>
    private Response RequestUnlock(LockState state, DateTimeOffset now) => clock.Now() is { } serverNow
        ? Update(state, s => Unlock.Request(s, serverNow > now ? serverNow : now), now)
        : Fail(NoServerTime, state, now);

    private Response Resend(LockState state, DateTimeOffset now)
    {
        alerts.Resend();
        return Ok(state, now);
    }

    private Response TryPin(LockState state, string pin, DateTimeOffset now)
    {
        var result = Unlock.TryPin(state, pin, now);
        store.Save(state);
        return result switch
        {
            Unlock.PinResult.Ok => Ok(state, now),
            Unlock.PinResult.TryLater => Fail(TooManyTries, state, now),
            _ => Fail(WrongPin, state, now),
        };
    }

    private Response SetCategories(LockState state, Request request, DateTimeOffset now)
    {
        state.Categories = Sorted(request.Categories);
        store.Save(state);
        filterChanged?.Invoke(state.Categories, state.CustomDomains);
        return Ok(state, now);
    }

    private Response SetCustomDomains(LockState state, Request request, DateTimeOffset now)
    {
        state.CustomDomains = CustomDomains.NormalizeAll(request.CustomDomains);
        store.Save(state);
        filterChanged?.Invoke(state.Categories, state.CustomDomains);
        return Ok(state, now);
    }

    private Response Update(LockState state, Action<LockState> change, DateTimeOffset now)
    {
        change(state);
        store.Save(state);
        return Ok(state, now);
    }

    /// <summary>Admin rights back first, then our account goes, so there's always an admin.</summary>
    private Response Remove(LockState state, DateTimeOffset now)
    {
        if (Levels.LocksAdminAccount(state.Level))
        {
            if (state.UserWasAdmin) host.SetAdmin(state.User, true);
            host.DeleteAdmin();
            host.DisarmSafetyNet();
        }
        store.Clear();
        if (Levels.RequiresUnlock(state.Level)) alerts.Removed();
        filterChanged?.Invoke([], []);
        LevelChanged?.Invoke(RestrictionLevel.Strict);
        return Ok(null, now);
    }

    /// <summary>A random admin password that's easy to write down: 4 groups of 5 letters and digits (100 bits).</summary>
    private static string NewRecoveryCode()
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // No 0/O or 1/I.
        while (true)
        {
            var chars = RandomNumberGenerator.GetItems<char>(alphabet, 20);
            var code = string.Join('-', chars.Chunk(5).Select(group => new string(group)));
            if (code.Any(char.IsAsciiDigit) && code.Any(char.IsAsciiLetter)) return code; // Meets Windows' password rules.
        }
    }

    private static Category[] Sorted(Category[]? categories) => [.. (categories ?? []).Distinct().Order()];

    private Response Ok(LockState? state, DateTimeOffset now) => new(true, Status: StatusOf(state, now));

    private Response Fail(string error, LockState? state, DateTimeOffset now) => new(false, error, StatusOf(state, now));

    private LockStatus StatusOf(LockState? state, DateTimeOffset now)
    {
        if (state is null) return new LockStatus(false, Missing: host.MissingProtection(RestrictionLevel.Strict)) { Available = lists.Available() };
        var trusted = Levels.RequiresUnlock(state.Level) ? alerts.Status() : null;
        return new LockStatus(true, state.Mode, Unlock.ReadyAt(state), state.WaitUntil > now ? state.WaitUntil : null,
            Unlock.IsReady(state, clock.Now()), state.Categories, host.MissingProtection(state.Level), trusted?.Contact, trusted?.State, state.Level,
            state.LockedAt, state.CustomDomains) { Available = lists.Available() };
    }
}
