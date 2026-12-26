package app.keeptomorrow.lock

import android.content.Context
import java.util.Base64

/** How the lock can be lifted: by a trusted person's PIN, or by the user after a waiting period. */
enum class UnlockMode { TRUSTED_PERSON, WAITING_PERIOD }

/** How strict protection is: from a simple VPN filter to full device-owner lockdown. */
enum class RestrictionLevel {
    LIGHT, STANDARD, STRICT;

    /** True when loosening or removing protection requires a PIN or waiting period. */
    val requiresUnlock: Boolean get() = this >= STANDARD

    /** True when Android device-owner policies must be in place. */
    val requiresDeviceOwner: Boolean get() = this == STRICT
}

/** Everything the lock remembers. Plain, so the rules can be unit-tested. */
class LockState(
    var locked: Boolean = false,
    var level: RestrictionLevel = RestrictionLevel.STRICT,
    var mode: UnlockMode = UnlockMode.TRUSTED_PERSON,
    var pin: Pin.Hash? = null,
    var failures: Int = 0,
    var waitUntil: Long = 0,
    var unlockRequestedAt: Long = 0,
    var maintenanceUntil: Long = 0,
    var lockedAt: Long = 0,
) {
    /** Whole days since [lockedAt], or 0 when unset or before [lockedAt]. Local only. */
    fun protectedDays(now: Long = System.currentTimeMillis()): Int {
        if (lockedAt <= 0L) return 0
        return ((now - lockedAt).coerceAtLeast(0L) / DAY_MS).toInt()
    }

    companion object {
        private const val PREFS = "lock"
        private const val DAY_MS = 24 * 60 * 60 * 1000L

        fun load(context: Context): LockState {
            val p = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
            val salt = p.getString("pin_salt", null)
            val hash = p.getString("pin_hash", null)
            return LockState(
                locked = p.getBoolean("locked", false),
                level = RestrictionLevel.valueOf(p.getString("level", RestrictionLevel.STRICT.name)!!),
                mode = UnlockMode.valueOf(p.getString("mode", UnlockMode.TRUSTED_PERSON.name)!!),
                pin = if (salt != null && hash != null) {
                    Pin.Hash(decode(salt), decode(hash), p.getInt("pin_iterations", 0))
                } else null,
                failures = p.getInt("failures", 0),
                waitUntil = p.getLong("wait_until", 0),
                unlockRequestedAt = p.getLong("unlock_requested_at", 0),
                maintenanceUntil = p.getLong("maintenance_until", 0),
                lockedAt = p.getLong("locked_at", 0),
            )
        }

        fun save(context: Context, state: LockState) {
            context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit()
                .clear()
                .putBoolean("locked", state.locked)
                .putString("level", state.level.name)
                .putString("mode", state.mode.name)
                .apply {
                    state.pin?.let {
                        putString("pin_salt", encode(it.salt))
                        putString("pin_hash", encode(it.hash))
                        putInt("pin_iterations", it.iterations)
                    }
                }
                .putInt("failures", state.failures)
                .putLong("wait_until", state.waitUntil)
                .putLong("unlock_requested_at", state.unlockRequestedAt)
                .putLong("maintenance_until", state.maintenanceUntil)
                .putLong("locked_at", state.lockedAt)
                .commit()
        }

        private fun encode(bytes: ByteArray) = Base64.getEncoder().encodeToString(bytes)
        private fun decode(text: String) = Base64.getDecoder().decode(text)
    }
}
