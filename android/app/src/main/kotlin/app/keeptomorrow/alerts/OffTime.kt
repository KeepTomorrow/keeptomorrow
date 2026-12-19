package app.keeptomorrow.alerts

import android.content.Context
import android.provider.Settings

/**
 * How long the filter was off while locked. The daily check-in reports it, so the trusted person
 * hears when protection was off for hours. Time the phone itself was switched off doesn't count.
 */
object OffTime {
    private const val PREFS = "off_time"
    private const val BOOT = "boot"

    /** The filter stopped or couldn't start. Calling it again while it's off saves the time so far. */
    fun stopped(context: Context) = change(context) { it.stopped(System.currentTimeMillis()) }

    fun running(context: Context) = change(context) { it.running(System.currentTimeMillis()) }

    /** After a reboot. The time since the last save went to switching the phone off and on. */
    fun booted(context: Context) = synchronized(this) {
        // Android 15 and later also say "booted" when a force-stopped app is opened again: the phone stayed on.
        val boot = bootCount(context)
        if (boot < 0 || prefs(context).getInt(BOOT, -1) != boot) change(context) { it.booted() }
    }

    /** A new lock starts at zero. */
    fun reset(context: Context) = change(context) { it.reset() }

    fun unreported(context: Context, now: Long): Long = synchronized(this) { load(context).unreported(now) }

    fun reported(context: Context, ms: Long) = change(context) { it.reported += ms }

    /** Plain, so the counting can be unit-tested. Times in milliseconds. */
    class Clock(var since: Long = 0, var total: Long = 0, var reported: Long = 0) {
        fun stopped(now: Long) {
            total += sinceStop(now)
            since = now
        }

        fun running(now: Long) {
            total += sinceStop(now)
            since = 0
        }

        fun booted() {
            since = 0
            reported = minOf(reported, total) // What was reported past the last save.
        }

        fun reset() {
            since = 0
            total = 0
            reported = 0
        }

        fun unreported(now: Long) = (total + sinceStop(now) - reported).coerceAtLeast(0)

        // A clock set back can't make it negative.
        private fun sinceStop(now: Long) = if (since == 0L) 0 else (now - since).coerceAtLeast(0)
    }

    private fun change(context: Context, step: (Clock) -> Unit) = synchronized(this) {
        val clock = load(context).also(step)
        prefs(context).edit()
            .putLong("since", clock.since)
            .putLong("total", clock.total)
            .putLong("reported", clock.reported)
            .putInt(BOOT, bootCount(context))
            .apply()
    }

    private fun load(context: Context): Clock {
        val p = prefs(context)
        return Clock(p.getLong("since", 0), p.getLong("total", 0), p.getLong("reported", 0))
    }

    private fun bootCount(context: Context) = Settings.Global.getInt(context.contentResolver, Settings.Global.BOOT_COUNT, -1)
    private fun prefs(context: Context) = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
}
