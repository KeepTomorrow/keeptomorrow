package app.keeptomorrow.lock

import android.content.Context
import android.content.pm.ApplicationInfo
import android.util.Log
import app.keeptomorrow.alerts.AlertJob
import app.keeptomorrow.alerts.Alerts
import app.keeptomorrow.filter.Category
import app.keeptomorrow.filter.FilterVpnService
import app.keeptomorrow.filter.ListUpdateJob
import app.keeptomorrow.update.AppUpdateJob

/**
 * Locking and unlocking the phone. Run off the main thread. Changes are synchronized so parallel
 * PIN tries can't slip past the wait between wrong tries.
 */
object Lock {
    private const val TAG = "Lock"
    private const val MAINTENANCE_MS = 60 * 60 * 1000L

    /**
     * Locks the phone, or changes how it unlocks while locked. With a trusted person, [pin] is
     * required. Returns problems, if any.
     */
    @Synchronized
    fun lock(context: Context, mode: UnlockMode, pin: String?): List<String> {
        require(mode == UnlockMode.WAITING_PERIOD || (pin != null && Pin.isValid(pin))) { "A valid PIN is needed" }
        LockState.save(context, LockState(locked = true, mode = mode, pin = pin?.let { Pin.hash(it) }))
        return reapply(context).also {
            FilterVpnService.send(context, FilterVpnService.ACTION_RELOAD) // Categories may have changed.
        }
    }

    /** Applies the rules again and restarts the filter if it isn't running. Returns problems, if any. */
    @Synchronized
    fun reapply(context: Context): List<String> {
        val state = LockState.load(context)
        if (!state.locked || !Policies.isOwner(context)) return emptyList()
        ReapplyJob.schedule(context)
        ListUpdateJob.schedule(context)
        AppUpdateJob.schedule(context)
        AlertJob.schedule(context)
        val maintenance = System.currentTimeMillis() < state.maintenanceUntil || isDebugBuild(context)
        val problems = Policies.apply(context, maintenance).toMutableList()
        // Android doesn't restart the filter by itself if its process dies.
        runCatching { FilterVpnService.start(context) }.onFailure { problems += "Filter: ${it.message}" }
        if (problems.isNotEmpty()) Log.w(TAG, "Rules not applied: ${problems.joinToString()}")
        return problems
    }

    /** Debug builds keep adb on so they can be tested on an emulator. Never give them to users. */
    private fun isDebugBuild(context: Context) =
        context.applicationInfo.flags and ApplicationInfo.FLAG_DEBUGGABLE != 0

    @Synchronized
    fun tryPin(context: Context, pin: String): Unlock.PinResult = update(context) {
        Unlock.tryPin(it, pin, System.currentTimeMillis())
    }

    @Synchronized
    fun requestUnlock(context: Context) = update(context) { Unlock.request(it, System.currentTimeMillis()) }

    @Synchronized
    fun cancelUnlockRequest(context: Context) = update(context) { Unlock.cancelRequest(it) }

    /** Developer options for one hour, e.g. for adb. Needs approval. */
    @Synchronized
    fun allowMaintenance(context: Context): List<String> {
        update(context) {
            it.maintenanceUntil = System.currentTimeMillis() + MAINTENANCE_MS
            Unlock.cancelRequest(it) // A waiting-period unlock is used up by one action.
        }
        return reapply(context)
    }

    /** Switches off the extra categories. Needs approval. */
    @Synchronized
    fun clearCategories(context: Context) {
        for (category in Category.entries) Category.set(context, category, on = false, approved = true)
        update(context) { Unlock.cancelRequest(it) }
        FilterVpnService.send(context, FilterVpnService.ACTION_RELOAD)
    }

    /** Lifts the whole lock. Needs approval. */
    @Synchronized
    fun remove(context: Context): List<String> {
        ReapplyJob.cancel(context)
        ListUpdateJob.cancel(context)
        AppUpdateJob.cancel(context)
        Alerts.removed(context)
        LockState.save(context, LockState())
        return Policies.remove(context).also { FilterVpnService.send(context, FilterVpnService.ACTION_STOP) }
    }

    private fun <T> update(context: Context, change: (LockState) -> T): T {
        val state = LockState.load(context)
        val requested = state.unlockRequestedAt
        return change(state).also {
            LockState.save(context, state)
            if (state.unlockRequestedAt != requested) AlertJob.soon(context) // The trusted person hears about it.
        }
    }
}
