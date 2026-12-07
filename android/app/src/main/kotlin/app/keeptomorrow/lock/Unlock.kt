package app.keeptomorrow.lock

/** The rules for lifting the lock. Callers save the state afterwards. */
object Unlock {
    /** Days a finished waiting period stays open before the request lapses. */
    const val OPEN_DAYS = 2
    private const val DAY_MS = 24 * 60 * 60 * 1000L
    private const val USE_WITHIN_MS = OPEN_DAYS * DAY_MS

    sealed interface PinResult {
        data object Ok : PinResult
        data object Wrong : PinResult
        class TryLater(val ms: Long) : PinResult
    }

    /**
     * Days from an unlock request until the lock opens. Without a trusted person that's the
     * normal way out; with one it's only an escape for when they can't be reached.
     */
    fun waitingDays(mode: UnlockMode): Int = when (mode) {
        UnlockMode.TRUSTED_PERSON -> 30
        UnlockMode.WAITING_PERIOD -> 7
    }

    fun tryPin(state: LockState, pin: String, now: Long): PinResult {
        if (state.waitUntil > now) return PinResult.TryLater(state.waitUntil - now)
        val stored = state.pin ?: return PinResult.Wrong
        if (Pin.matches(pin, stored)) {
            state.failures = 0
            state.waitUntil = 0
            return PinResult.Ok
        }
        state.failures++
        state.waitUntil = now + Pin.waitAfter(state.failures)
        return PinResult.Wrong
    }

    /** Starts the waiting period. Asking again doesn't restart it. */
    fun request(state: LockState, now: Long) {
        if (state.unlockRequestedAt == 0L) state.unlockRequestedAt = now
    }

    fun cancelRequest(state: LockState) {
        state.unlockRequestedAt = 0
    }

    fun readyAt(state: LockState): Long? =
        state.unlockRequestedAt.takeIf { it > 0 }?.plus(waitingDays(state.mode) * DAY_MS)

    /** Open from the end of the waiting period for two days; after that the request lapses. */
    fun isReady(state: LockState, now: Long): Boolean =
        readyAt(state)?.let { now in it until it + USE_WITHIN_MS } == true

    fun hasLapsed(state: LockState, now: Long): Boolean =
        readyAt(state)?.let { now >= it + USE_WITHIN_MS } == true

    /** True when moving from [current] to [wanted] tightens restrictions (always allowed). */
    fun isUpgrade(current: RestrictionLevel, wanted: RestrictionLevel): Boolean = wanted > current

    /** True when moving from [current] to [wanted] loosens restrictions (requires an unlock). */
    fun isDowngrade(current: RestrictionLevel, wanted: RestrictionLevel): Boolean = wanted < current

    /** True when changing from [current] to [wanted] requires approval (PIN or waiting period). */
    fun needsUnlockForLevel(current: RestrictionLevel, wanted: RestrictionLevel): Boolean =
        current.requiresUnlock && isDowngrade(current, wanted)
}
