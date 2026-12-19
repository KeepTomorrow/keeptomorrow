package app.keeptomorrow.guard

import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.provider.Settings
import app.keeptomorrow.BuildConfig
import app.keeptomorrow.lock.LockState
import app.keeptomorrow.lock.RestrictionLevel

/**
 * The app guard, in the Google Play edition only (GuardService there). It closes listed gambling
 * apps, and at Standard it closes the screens that would switch KeepTomorrow off until an unlock.
 */
object Guard {
    private const val SERVICE = "app.keeptomorrow.guard.GuardService"

    fun isOn(context: Context): Boolean {
        if (!BuildConfig.HAS_GUARD) return false
        val ours = ComponentName(context.packageName, SERVICE)
        val enabled = Settings.Secure.getString(context.contentResolver, Settings.Secure.ENABLED_ACCESSIBILITY_SERVICES)
        return enabled.orEmpty().split(':').any { ComponentName.unflattenFromString(it) == ours }
    }

    /** Where the user turns it on. Its own page needs a system permission, so this is the list. */
    fun settings(): Intent = Intent(Settings.ACTION_ACCESSIBILITY_SETTINGS)

    /** Whether KeepTomorrow's own off switches are closed: only at Standard while locked. */
    fun guardsOffSwitches(lock: LockState) = lock.locked && lock.level == RestrictionLevel.STANDARD
}
