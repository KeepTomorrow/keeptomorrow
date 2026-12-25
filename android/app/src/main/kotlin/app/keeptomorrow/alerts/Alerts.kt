package app.keeptomorrow.alerts

import android.content.Context
import app.keeptomorrow.lock.LockState
import app.keeptomorrow.lock.Unlock
import app.keeptomorrow.lock.UnlockMode
import app.keeptomorrow.ui.AppLocale
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import java.io.IOException

/** Who gets the emails, and the user's first name to show in them. */
class Contact(val email: String, val name: String?) {
    companion object {
        // The server's checks (server/src/trusted.ts), so it never refuses what the app took.
        private val EMAIL = Regex("""[^\s\p{Z}@<>()\[\],;:"]+@[a-z0-9-]+(\.[a-z0-9-]+)+""")
        private val NAME = Regex("""[\p{L}\p{M}'’ -]{1,40}""")

        /** The address as the server keeps it, or null if it isn't one. */
        fun email(input: String) = input.trim().lowercase().takeIf { it.length <= 254 && EMAIL.matches(it) }

        /** The first name is optional. */
        fun isName(input: String) = input.isBlank() || NAME.matches(input.trim())

        fun of(email: String, name: String): Contact? =
            email(email)?.takeIf { isName(name) }?.let { Contact(it, name.trim().ifEmpty { null }) }
    }
}

/** Where the trusted person stands, as the home screen shows it. */
enum class Trusted { SENDING, WAITING, CONFIRMED, STOPPED, LIMITED, NOT_SENT }

/**
 * What the server should know, and what it was told. The screens change the first three fields and
 * [Alerts.sync] only the others, so neither undoes the other's changes. Plain, so sync can be unit-tested.
 */
class AlertState(
    var contact: Contact? = null,
    var confirmsWanted: Int = 0, // One more for each confirm email the user asked for.
    var removals: Int = 0, // One more each time the lock was removed.
    var device: Api.Device? = null,
    var confirmsSent: Int = 0,
    var refused: Int = 0, // The last confirm email the server refused (LIMITED or NOT_SENT).
    var trusted: Trusted = Trusted.WAITING, // The server's last word about them.
    var unlockSentFor: Long = 0, // The pending unlock request the server knows of, by when it was made (0: none).
    var removalsSent: Int = 0,
)

/**
 * Emails to the trusted person, if the user agreed. Our server hears when the phone checks in (and how
 * long protection was off), when an unlock is requested or cancelled and when the lock is removed, and
 * emails them about it. Locking never waits for the server: [AlertJob] sends the changes, and tries
 * again until they get through.
 */
object Alerts {
    private const val PREFS = "alerts"
    private const val MINUTE = 60 * 1000L
    private const val DAY = 24 * 60 * MINUTE
    private val syncing = Any()
    private val version = MutableStateFlow(0)

    /** Changes whenever [status] may have changed. */
    val changes: StateFlow<Int> = version.asStateFlow()

    fun contact(context: Context) = load(context).contact

    /** The trusted person's address and where they stand, or null if no one gets emails. */
    fun status(context: Context) = status(load(context))

    /** After locking: [contact] gets the emails, or no one. */
    fun choose(context: Context, contact: Contact?) {
        val prefs = prefs(context)
        if (mustSend(load(context), contact)) {
            prefs.edit()
                .putString("email", contact?.email)
                .putString("name", contact?.name)
                .putInt("confirms_wanted", prefs.getInt("confirms_wanted", 0) + 1)
                .commit()
        }
        changed(context)
    }

    /** Sends the confirm email again. */
    fun resend(context: Context) {
        val prefs = prefs(context)
        prefs.edit().putInt("confirms_wanted", prefs.getInt("confirms_wanted", 0) + 1).commit()
        changed(context)
    }

    /** The lock is removed: the server tells a confirmed trusted person, then deletes this phone. */
    fun removed(context: Context) {
        val prefs = prefs(context)
        prefs.edit().remove("email").remove("name").putInt("removals", prefs.getInt("removals", 0) + 1).commit()
        changed(context)
    }

    /** Brings the server up to date. Call off the main thread. Throws if something must be tried again. */
    fun sync(context: Context, api: Api = Api()) = synchronized(syncing) {
        val state = load(context)
        val now = System.currentTimeMillis()
        val off = OffTime.unreported(context, now)
        val locale = AppLocale.currentCode(context)
        sync(state, LockState.load(context), api, now, (off / MINUTE).toInt(), locale) { save(context, state) }
        OffTime.reported(context, off) // Also without a trusted person, so it isn't reported to a later one.
    }

    /** Whether choosing [contact] must reach the server: someone new, a new name, or the same person after STOPPED. */
    internal fun mustSend(state: AlertState, contact: Contact?) =
        contact?.email != state.contact?.email || contact?.name != state.contact?.name ||
            (contact != null && status(state)?.second == Trusted.STOPPED)

    internal fun status(state: AlertState): Pair<String, Trusted>? {
        val email = state.contact?.email ?: return null
        return email to when (state.confirmsWanted) {
            state.confirmsSent -> state.trusted
            state.refused -> state.trusted // The server refused this very email.
            else -> Trusted.SENDING
        }
    }

    internal fun sync(
        state: AlertState,
        lock: LockState,
        api: Api,
        now: Long,
        offMinutes: Int = 0,
        locale: String? = null,
        save: () -> Unit,
    ) {
        if (state.removalsSent != state.removals) {
            state.device?.let { device -> end { api.remove(device) } }
            state.device = null
            state.removalsSent = state.removals
            save()
        }
        if (!lock.locked || !lock.level.requiresUnlock || lock.mode != UnlockMode.TRUSTED_PERSON || state.contact == null) {
            val device = state.device ?: return
            if (lock.locked) end { api.leave(device) } // Ends the trusted person first, so deleting emails no one.
            end { api.remove(device) }
            state.device = null
            save()
            return
        }
        try {
            update(state, lock, api, now, offMinutes, locale, save)
        } catch (e: Api.Refused) {
            if (e.code != 401) throw e
            state.device = null // The server forgot this phone, after 90 days without a check-in: start again.
            save()
            update(state, lock, api, now, offMinutes, locale, save)
        }
    }

    private fun update(state: AlertState, lock: LockState, api: Api, now: Long, offMinutes: Int, locale: String?, save: () -> Unit) {
        val contact = state.contact!!
        val device = state.device ?: api.register().also {
            state.device = it
            state.confirmsSent = 0 // So the trusted person is asked again.
            state.refused = 0
            state.unlockSentFor = 0
            save()
        }
        if (state.confirmsSent != state.confirmsWanted) {
            val wanted = state.confirmsWanted
            state.trusted = try {
                api.setTrusted(device, contact.email, contact.name, locale)
                state.confirmsSent = wanted
                Trusted.WAITING
            } catch (e: Api.Refused) {
                when (e.code) {
                    429 -> Trusted.LIMITED // Too many confirm emails today: the daily check-in tries again.
                    502 -> Trusted.NOT_SENT // The email didn't go out: tried again soon.
                    else -> throw e
                }.also { state.refused = wanted }
            }
            save()
        }
        // The old request may have lapsed or been used up, and a new one made, before the server heard.
        val requested = if (Unlock.hasLapsed(lock, now)) 0L else lock.unlockRequestedAt
        if (state.unlockSentFor != 0L && state.unlockSentFor != requested) {
            api.unlockCancelled(device)
            state.unlockSentFor = 0
            save()
        }
        if (requested != 0L && state.unlockSentFor == 0L) {
            // The days still to wait (0 once it's open), so the email is right even if it goes out late.
            val readyAt = Unlock.readyAt(lock)!!
            api.unlockRequested(device, ((readyAt - now + DAY - 1) / DAY).toInt().coerceIn(0, 60))
            state.unlockSentFor = requested
            save()
        }
        api.checkIn(device, offMinutes) // Past about 6 hours, the server emails a confirmed trusted person.
        if (state.confirmsSent == state.confirmsWanted) {
            state.trusted = when (api.confirmed(device)) {
                true -> Trusted.CONFIRMED
                false -> Trusted.WAITING
                null -> Trusted.STOPPED
            }
            save()
        }
        if (state.trusted == Trusted.NOT_SENT) throw IOException("Email not sent")
    }

    /** Ends a registration. A 401 means the server already forgot it. */
    private fun end(call: () -> Unit) {
        try {
            call()
        } catch (e: Api.Refused) {
            if (e.code != 401) throw e
        }
    }

    private fun changed(context: Context) {
        version.update { it + 1 }
        AlertJob.soon(context)
        AlertJob.schedule(context)
    }

    private fun load(context: Context): AlertState {
        val p = prefs(context)
        val id = p.getString("id", null)
        val secret = p.getString("secret", null)
        return AlertState(
            contact = p.getString("email", null)?.let { Contact(it, p.getString("name", null)) },
            confirmsWanted = p.getInt("confirms_wanted", 0),
            removals = p.getInt("removals", 0),
            device = if (id != null && secret != null) Api.Device(id, secret) else null,
            confirmsSent = p.getInt("confirms_sent", 0),
            refused = p.getInt("refused", 0),
            trusted = Trusted.valueOf(p.getString("trusted", Trusted.WAITING.name)!!),
            unlockSentFor = p.getLong("unlock_sent_for", 0),
            removalsSent = p.getInt("removals_sent", 0),
        )
    }

    /** Saves only what sync changes. */
    private fun save(context: Context, state: AlertState) {
        prefs(context).edit()
            .putString("id", state.device?.id)
            .putString("secret", state.device?.secret)
            .putInt("confirms_sent", state.confirmsSent)
            .putInt("refused", state.refused)
            .putString("trusted", state.trusted.name)
            .putLong("unlock_sent_for", state.unlockSentFor)
            .putInt("removals_sent", state.removalsSent)
            .commit()
        version.update { it + 1 }
    }

    private fun prefs(context: Context) = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
}
