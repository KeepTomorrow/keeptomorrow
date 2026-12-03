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
internal sealed class WindowsLock(LockStore store, Alerts alerts, Lists lists, SafetyNet safetyNet, ServerClock clock, ILogger<WindowsLock> log)
{
    private const string WrongPin = "Wrong PIN.";
    private const string TooManyTries = "Too many wrong tries.";
    private const string NoServerTime = "Starting the wait needs the internet, to check the date. Please connect and try again.";

    private readonly object gate = new();
    private Action<IReadOnlyList<Category>>? categoriesChanged;
    private DateTimeOffset askedTime;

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
                Command.Lock when request.Mode != UnlockMode.WaitingPeriod && !Pin.IsValid(request.NewPin ?? "") =>
                    Fail($"The PIN needs at least {Pin.MinLength} digits.", state, now),
                Command.Lock when request.Contact?.IsValid() == false => Fail("That email address or first name can't be used.", state, now),
                Command.Lock when state is null => Lock(null, request, callerSid, now),
                _ when state is null => Fail("Not locked.", state, now),
                Command.Unlock => TryPin(state, request.Pin ?? "", now),
                Command.RequestUnlock => RequestUnlock(state, now),
                Command.CancelUnlock => Update(state, Unlock.CancelRequest, now),
                Command.ResendConfirmEmail => Resend(state, now),
                Command.SetCategories or Command.Lock or Command.Remove => Change(state, request, now),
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
    public void WatchCategories(Action<IReadOnlyList<Category>> apply)
    {
        lock (gate)
        {
            apply(CategoriesOn());
            categoriesChanged += apply;
        }
    }

    /// <summary>
    /// A damaged lock file mustn't stop the filter. It then blocks every category (switching one off needs an
    /// unlock), and the lock stays as it is: every request fails until the file is fixed.
    /// </summary>
    private IReadOnlyList<Category> CategoriesOn()
    {
        try
        {
            return store.Load()?.Categories ?? [];
        }
        catch (JsonException e)
        {
            log.LogError(e, "The lock file can't be read");
            return Enum.GetValues<Category>();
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
                Command.Lock => Lock(state, request, state.User, now),
                _ => Remove(state, now),
            },
        };
    }

    /// <summary>
    /// Locks the PC, or changes how an existing lock (<paramref name="old"/>) unlocks and keeps its
    /// categories. Either way our admin account gets a new password, so an earlier recovery code stops working.
    /// </summary>
    private Response Lock(LockState? old, Request request, string user, DateTimeOffset now)
    {
        var mode = request.Mode ?? UnlockMode.TrustedPerson;
        if (old is null && Accounts.OtherAdmins(user) is { Count: > 0 } others)
        {
            return Fail($"Make these accounts standard users first: {string.Join(", ", others)}.", null, now);
        }

        var state = new LockState
        {
            Mode = mode,
            PinHash = mode == UnlockMode.TrustedPerson ? Pin.Create(request.NewPin!) : null,
            Categories = old?.Categories ?? Sorted(request.Categories),
            User = user,
            UserWasAdmin = old?.UserWasAdmin ?? Accounts.IsAdmin(user),
        };
        var password = NewRecoveryCode();
        Accounts.CreateAdmin(password); // Before taking the user's rights, so there's always an admin.
        store.SavePassword(password);
        store.Save(state);
        try
        {
            safetyNet.Arm(user, Unlock.WaitingDays(mode));
            if (old is null) Accounts.SetAdmin(user, false);
        }
        catch when (old is null)
        {
            Remove(state, now);
            throw;
        }
        if (old is null) categoriesChanged?.Invoke(state.Categories);
        alerts.Choose(mode == UnlockMode.TrustedPerson ? request.Contact : null); // A waiting period emails no one.
        return new Response(true, Status: StatusOf(state, now), RecoveryCode: mode == UnlockMode.TrustedPerson ? password : null);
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
        categoriesChanged?.Invoke(state.Categories);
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
        if (state.UserWasAdmin) Accounts.SetAdmin(state.User, true);
        Accounts.DeleteAdmin();
        store.Clear();
        safetyNet.Disarm();
        alerts.Removed();
        categoriesChanged?.Invoke([]);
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
        if (state is null) return new LockStatus(false, Missing: Protection.Missing()) { Available = lists.Available() };
        var trusted = alerts.Status();
        return new LockStatus(true, state.Mode, Unlock.ReadyAt(state), state.WaitUntil > now ? state.WaitUntil : null,
            Unlock.IsReady(state, clock.Now()), state.Categories, Protection.Missing(), trusted?.Contact, trusted?.State) { Available = lists.Available() };
    }
}
