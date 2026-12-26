package app.keeptomorrow.lock

import android.content.Context
import android.content.pm.ApplicationInfo
import android.net.VpnService
import android.util.Log
import app.keeptomorrow.BuildConfig
import app.keeptomorrow.R
import app.keeptomorrow.alerts.AlertJob
import app.keeptomorrow.alerts.Alerts
import app.keeptomorrow.alerts.OffTime
import app.keeptomorrow.filter.Category
import app.keeptomorrow.filter.CustomDomains
import app.keeptomorrow.filter.FilterVpnService
import app.keeptomorrow.filter.ListUpdateJob
import app.keeptomorrow.filter.ProtectionNotice
import app.keeptomorrow.update.AppUpdateJob

/**
 * Locking and unlocking the phone. Run off the main thread. Changes are synchronized so parallel
 * PIN tries can't slip past the wait between wrong tries.
 */
object Lock {
    private const val TAG = "Lock"
    private const val MAINTENANCE_MS = 60 * 60 * 1000L

    /**
     * Activates protection at [level], or changes how it unlocks while locked. With a trusted person
     * at Standard or Strict, [pin] is required. Returns problems, if any.
     */
    @Synchronized
    fun lock(
        context: Context,
        mode: UnlockMode,
        pin: String?,
        level: RestrictionLevel = RestrictionLevel.STRICT,
    ): List<String> {
        require(!level.requiresUnlock || mode == UnlockMode.WAITING_PERIOD || (pin != null && Pin.isValid(pin))) {
            "A valid PIN is needed"
        }
        val existing = LockState.load(context)
        val since = if (existing.locked && existing.lockedAt > 0L) existing.lockedAt else System.currentTimeMillis()
        val state = if (!level.requiresUnlock) {
            LockState(locked = true, level = RestrictionLevel.LIGHT, mode = UnlockMode.WAITING_PERIOD, lockedAt = since)
        } else {
            LockState(locked = true, level = level, mode = mode, pin = pin?.let { Pin.hash(it) }, lockedAt = since)
        }
        LockState.save(context, state)
        OffTime.reset(context)
        return reapply(context).also {
            FilterVpnService.send(context, FilterVpnService.ACTION_RELOAD) // Categories may have changed.
        }
    }

    /**
     * Upgrades an existing Standard lock to Strict once device-owner setup is complete,
     * keeping the existing unlock method, PIN and trusted person.
     */
    @Synchronized
    fun upgradeToStrict(context: Context): List<String> {
        val state = LockState.load(context)
        if (!state.locked || state.level != RestrictionLevel.STANDARD) return emptyList()
        state.level = RestrictionLevel.STRICT
        LockState.save(context, state)
        return reapply(context)
    }

    /**
     * Downgrades to a lighter [target] level after an unlock has been approved.
     * Leaving Strict removes device-owner policies while keeping the VPN filter active.
     */
    @Synchronized
    fun downgrade(context: Context, target: RestrictionLevel): List<String> {
        val state = LockState.load(context)
        require(Unlock.isDowngrade(state.level, target)) { "Not a downgrade" }
        val wasStrict = state.level.requiresDeviceOwner
        val problems = mutableListOf<String>()
        if (wasStrict) {
            AppUpdateJob.cancel(context)
            if (Policies.isOwner(context)) problems += Policies.remove(context)
        }
        if (!target.requiresUnlock) {
            Alerts.removed(context)
            LockState.save(
                context,
                LockState(locked = true, level = RestrictionLevel.LIGHT, mode = UnlockMode.WAITING_PERIOD, lockedAt = state.lockedAt),
            )
        } else {
            state.level = target
            Unlock.cancelRequest(state) // A waiting-period unlock is used up by one action.
            LockState.save(context, state)
        }
        return problems + reapply(context)
    }

    /** Applies the rules for the active level and restarts the filter if needed. Returns problems, if any. */
    @Synchronized
    fun reapply(context: Context): List<String> {
        val state = LockState.load(context)
        if (!state.locked) return emptyList()
        ReapplyJob.schedule(context)
        ListUpdateJob.schedule(context)
        val problems = mutableListOf<String>()
        if (state.level.requiresDeviceOwner) {
            if (!Policies.isOwner(context)) return listOf(context.getString(R.string.problem_device_owner_inactive))
            if (BuildConfig.SUPPORTS_STRICT) AppUpdateJob.schedule(context)
            AlertJob.schedule(context)
            val maintenance = System.currentTimeMillis() < state.maintenanceUntil || isDebugBuild(context)
            problems += Policies.apply(context, maintenance)
        } else {
            if (state.level.requiresUnlock) AlertJob.schedule(context)
            if (VpnService.prepare(context) != null) {
                OffTime.stopped(context)
                ProtectionNotice.showStopped(context)
                problems += context.getString(R.string.problem_vpn_permission_off)
                return problems
            }
        }
        // Android doesn't restart the filter by itself if its process dies.
        runCatching { FilterVpnService.start(context) }.onFailure {
            OffTime.stopped(context)
            ProtectionNotice.showStopped(context)
            problems += context.getString(R.string.problem_filter_error, it.message.orEmpty())
        }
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

    /** Clears user-added custom blocked sites. Needs approval at Standard and Strict. */
    @Synchronized
    fun clearCustomDomains(context: Context) {
        CustomDomains.clear(context, approved = true)
        update(context) { Unlock.cancelRequest(it) }
        FilterVpnService.send(context, FilterVpnService.ACTION_RELOAD)
    }

    /** Lifts the whole lock. Needs approval at Standard and Strict. */
    @Synchronized
    fun remove(context: Context): List<String> {
        val state = LockState.load(context)
        ReapplyJob.cancel(context)
        ListUpdateJob.cancel(context)
        AppUpdateJob.cancel(context)
        if (state.level.requiresUnlock) Alerts.removed(context)
        LockState.save(context, LockState())
        OffTime.reset(context)
        val problems = if (Policies.isOwner(context)) Policies.remove(context) else emptyList()
        ProtectionNotice.clearStopped(context)
        FilterVpnService.send(context, FilterVpnService.ACTION_STOP)
        return problems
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
