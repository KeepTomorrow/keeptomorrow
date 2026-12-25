using System.Text.Json;
using KeepTomorrow.Lock;
using Microsoft.Extensions.Logging;

namespace KeepTomorrow.Service;

/// <summary>What the user chose. The app's requests change it, and the sync only reads it.</summary>
internal sealed class AlertChoice
{
    public Contact? Contact { get; set; }
    public int ConfirmsWanted { get; set; } // One more for each confirm email the user asked for.
    public int Removals { get; set; } // One more each time the lock was removed.
}

/// <summary>What the server was told, and its last word. Only the sync changes it, so neither undoes the other's changes.</summary>
internal sealed class ServerState
{
    public Api.Device? Device { get; set; }
    public int ConfirmsSent { get; set; }
    public int Refused { get; set; } // The last confirm email the server refused (Limited or NotSent).
    public Trusted Trusted { get; set; } = Trusted.Waiting;
    public DateTimeOffset? UnlockSentFor { get; set; } // The pending unlock request the server knows of, by when it was made.
    public int RemovalsSent { get; set; }
}

/// <summary>
/// Emails to the trusted person, if the user agreed, the same as on Android. Our server hears when the PC
/// checks in, when an unlock is requested or cancelled and when the lock is removed, and emails them about it.
/// Only the service talks to it, with a secret the user can't read, so they can't fake any of that. Locking
/// never waits for the server: <see cref="AlertJob"/> sends the changes and tries again until they get through.
/// </summary>
internal sealed class Alerts(LockStore store, Api api)
{
    private const string ChoiceFile = "alerts.json";
    private const string ServerFile = "server.json";

    private readonly object files = new();
    private readonly SemaphoreSlim syncing = new(1, 1);
    private DateTimeOffset askedConfirmed;

    /// <summary>Raised when the server should hear something soon.</summary>
    public event Action? Changed;

    /// <summary>The trusted person and where they stand, or null if no one gets emails.</summary>
    public (Contact Contact, Trusted State)? Status()
    {
        lock (files) return Status(OrNew(LoadChoice), OrNew(LoadServer));
    }

    /// <summary>After locking: <paramref name="contact"/> gets the emails, or no one.</summary>
    public void Choose(Contact? contact) => Change(choice =>
    {
        if (!MustSend(choice, OrNew(LoadServer), contact)) return false;
        choice.Contact = contact;
        choice.ConfirmsWanted++;
        return true;
    });

    /// <summary>Sends the confirm email again.</summary>
    public void Resend() => Change(choice =>
    {
        choice.ConfirmsWanted++;
        return true;
    });

    /// <summary>The lock is removed: the server tells a confirmed trusted person, then deletes this PC.</summary>
    public void Removed() => Change(choice =>
    {
        choice.Contact = null;
        choice.Removals++;
        return true;
    });

    /// <summary>The lock changed, e.g. an unlock was requested, so the trusted person hears about it.</summary>
    public void LockChanged() => Changed?.Invoke();

    /// <summary>They may have confirmed since: asks the server, at most once a minute.</summary>
    public void Refresh()
    {
        if (Status()?.State != Trusted.Waiting || DateTimeOffset.UtcNow - askedConfirmed < TimeSpan.FromMinutes(1)) return;
        askedConfirmed = DateTimeOffset.UtcNow;
        Changed?.Invoke();
    }

    /// <summary>
    /// Brings the server up to date with <paramref name="lockState"/>, at <paramref name="now"/> by the server's clock.
    /// Throws if something must be tried again.
    /// </summary>
    public async Task SyncAsync(LockState? lockState, DateTimeOffset now, CancellationToken stop)
    {
        await syncing.WaitAsync(stop);
        try
        {
            AlertChoice choice;
            ServerState state;
            lock (files)
            {
                choice = LoadChoice();
                state = LoadServer();
            }
            await SyncAsync(choice, state, lockState, api, now, () =>
            {
                lock (files) store.Save(ServerFile, state);
            }, stop);
        }
        finally
        {
            syncing.Release();
        }
    }

    /// <summary>Whether choosing <paramref name="contact"/> must reach the server: someone new, a new name, or the same person after they stopped.</summary>
    internal static bool MustSend(AlertChoice choice, ServerState state, Contact? contact) =>
        contact?.Email != choice.Contact?.Email || contact?.Name != choice.Contact?.Name ||
        contact?.Locale != choice.Contact?.Locale ||
        (contact is not null && Status(choice, state)?.State == Trusted.Stopped);

    internal static (Contact Contact, Trusted State)? Status(AlertChoice choice, ServerState state) =>
        choice.Contact is not { } contact ? null
        : (contact, choice.ConfirmsWanted == state.ConfirmsSent || choice.ConfirmsWanted == state.Refused ? state.Trusted : Trusted.Sending);

    internal static async Task SyncAsync(AlertChoice choice, ServerState state, LockState? lockState, Api api, DateTimeOffset now,
        Action save, CancellationToken stop)
    {
        if (state.RemovalsSent != choice.Removals)
        {
            if (state.Device is { } removed) await EndAsync(api.RemoveAsync(removed, stop));
            state.Device = null;
            state.RemovalsSent = choice.Removals;
            save();
        }
        if (lockState is null || !Levels.RequiresUnlock(lockState.Level) || lockState.Mode != UnlockMode.TrustedPerson || choice.Contact is null)
        {
            if (state.Device is not { } device) return;
            if (lockState is not null) await EndAsync(api.LeaveAsync(device, stop)); // Ends the trusted person first, so deleting emails no one.
            await EndAsync(api.RemoveAsync(device, stop));
            state.Device = null;
            save();
            return;
        }
        try
        {
            await UpdateAsync(choice, state, lockState, api, now, save, stop);
        }
        catch (Api.Refused e) when (e.Code == 401)
        {
            state.Device = null; // The server forgot this PC, after 90 days without a check-in: start again.
            save();
            await UpdateAsync(choice, state, lockState, api, now, save, stop);
        }
    }

    private static async Task UpdateAsync(AlertChoice choice, ServerState state, LockState lockState, Api api, DateTimeOffset now,
        Action save, CancellationToken stop)
    {
        var contact = choice.Contact!;
        if (state.Device is not { } device)
        {
            device = state.Device = await api.RegisterAsync(stop);
            state.ConfirmsSent = 0; // So the trusted person is asked again.
            state.Refused = 0;
            state.UnlockSentFor = null;
            save();
        }
        if (state.ConfirmsSent != choice.ConfirmsWanted)
        {
            try
            {
                await api.SetTrustedAsync(device, contact.Email, contact.Name, stop, contact.Locale);
                state.ConfirmsSent = choice.ConfirmsWanted;
                state.Trusted = Trusted.Waiting;
            }
            catch (Api.Refused e) when (e.Code is 429 or 502)
            {
                // 429: too many confirm emails today, so the daily check-in tries again. 502: the email didn't go out, tried again soon.
                state.Trusted = e.Code == 429 ? Trusted.Limited : Trusted.NotSent;
                state.Refused = choice.ConfirmsWanted;
            }
            save();
        }
        // The old request may have lapsed or been used up, and a new one made, before the server heard.
        var requested = Unlock.HasLapsed(lockState, now) ? null : lockState.UnlockRequestedAt;
        if (state.UnlockSentFor is not null && state.UnlockSentFor != requested)
        {
            await api.UnlockCancelledAsync(device, stop);
            state.UnlockSentFor = null;
            save();
        }
        if (requested is not null && state.UnlockSentFor is null)
        {
            // Count whole elapsed days. A request clock just ahead of the server hasn't added a day.
            var elapsedDays = (now - requested.Value).Days;
            var days = Unlock.WaitingDays(lockState.Mode) - elapsedDays;
            await api.UnlockRequestedAsync(device, Math.Clamp(days, 0, 60), stop);
            state.UnlockSentFor = requested;
            save();
        }
        await api.CheckInAsync(device, stop);
        if (state.ConfirmsSent == choice.ConfirmsWanted)
        {
            state.Trusted = await api.ConfirmedAsync(device, stop) switch
            {
                true => Trusted.Confirmed,
                false => Trusted.Waiting,
                null => Trusted.Stopped,
            };
            save();
        }
        if (state.Trusted == Trusted.NotSent) throw new IOException("Email not sent");
    }

    /// <summary>Ends a registration. A 401 means the server already forgot it.</summary>
    private static async Task EndAsync(Task call)
    {
        try
        {
            await call;
        }
        catch (Api.Refused e) when (e.Code == 401)
        {
            // Gone already.
        }
    }

    private void Change(Func<AlertChoice, bool> change)
    {
        lock (files)
        {
            var choice = OrNew(LoadChoice);
            if (!change(choice)) return;
            store.Save(ChoiceFile, choice);
        }
        Changed?.Invoke();
    }

    private AlertChoice LoadChoice() => store.Load<AlertChoice>(ChoiceFile) ?? new();

    private ServerState LoadServer() => store.Load<ServerState>(ServerFile) ?? new();

    /// <summary>
    /// The lock mustn't depend on these files, so the app's requests start a damaged one over. The sync fails on
    /// it instead: check-ins stop, and the server emails the trusted person about that.
    /// </summary>
    private static T OrNew<T>(Func<T> load) where T : new()
    {
        try
        {
            return load();
        }
        catch (JsonException)
        {
            return new();
        }
    }
}

/// <summary>Brings the server up to date (<see cref="Alerts.SyncAsync"/>): daily, and soon after each change.</summary>
internal sealed class AlertJob : DailyJob
{
    private readonly Alerts alerts;
    private readonly WindowsLock windowsLock;
    private readonly ServerClock clock;

    public AlertJob(Alerts alerts, WindowsLock windowsLock, ServerClock clock, ILogger<AlertJob> log) : base(log)
    {
        this.alerts = alerts;
        this.windowsLock = windowsLock;
        this.clock = clock;
        alerts.Changed += Soon;
    }

    /// <summary>Without the server's time, it can't reach the server either, so this PC's time is never used for long.</summary>
    protected override async Task WorkAsync(CancellationToken stop)
    {
        if (clock.Now() is null) await clock.AskAsync();
        await alerts.SyncAsync(windowsLock.State(), clock.Now() ?? DateTimeOffset.UtcNow, stop);
    }
}
