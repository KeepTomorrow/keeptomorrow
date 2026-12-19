package app.keeptomorrow.lock

import android.Manifest
import android.app.admin.DevicePolicyManager
import android.content.ComponentName
import android.content.Context
import android.os.Build
import android.os.Bundle
import android.os.UserManager
import app.keeptomorrow.filter.GamblingApps

/**
 * The device-owner rules that make the lock hold. Android enforces them itself, so they stay
 * in force in safe mode and while the app isn't running. Call off the main thread.
 */
object Policies {

    private val RESTRICTIONS = listOfNotNull(
        UserManager.DISALLOW_SAFE_BOOT,
        UserManager.DISALLOW_FACTORY_RESET,
        UserManager.DISALLOW_ADD_USER,
        UserManager.DISALLOW_USER_SWITCH,
        @Suppress("DEPRECATION") UserManager.DISALLOW_ADD_MANAGED_PROFILE,
        UserManager.DISALLOW_CONFIG_VPN, // Other VPNs can't start; ours is always on.
        UserManager.DISALLOW_CONFIG_PRIVATE_DNS, // Private DNS could skip our filter.
        UserManager.DISALLOW_CONFIG_DATE_TIME, // Keeps PIN waits and the waiting period honest.
        UserManager.DISALLOW_INSTALL_UNKNOWN_SOURCES_GLOBALLY,
        UserManager.DISALLOW_NETWORK_RESET,
        if (Build.VERSION.SDK_INT >= 35) UserManager.DISALLOW_ADD_PRIVATE_PROFILE else null,
    )

    /** Chromium browsers read this managed setting; it stops them using their own encrypted DNS. */
    private val CHROMIUM_BROWSERS = listOf(
        "com.android.chrome", "com.chrome.beta", "com.microsoft.emmx", "com.brave.browser",
    )

    fun isOwner(context: Context): Boolean =
        dpm(context).isDeviceOwnerApp(context.packageName)

    /** Applies every rule. Returns problems; empty means all applied. */
    fun apply(context: Context, maintenance: Boolean): List<String> = collectProblems { attempt ->
        val dpm = dpm(context)
        val admin = admin(context)

        attempt("Private DNS") {
            if (dpm.getGlobalPrivateDnsMode(admin) != DevicePolicyManager.PRIVATE_DNS_MODE_OPPORTUNISTIC) {
                dpm.setGlobalPrivateDnsModeOpportunistic(admin)
            }
        }
        for (restriction in RESTRICTIONS) attempt(restriction) { dpm.addUserRestriction(admin, restriction) }
        attempt("Developer options") {
            if (maintenance) dpm.clearUserRestriction(admin, UserManager.DISALLOW_DEBUGGING_FEATURES)
            else dpm.addUserRestriction(admin, UserManager.DISALLOW_DEBUGGING_FEATURES)
        }
        attempt("Automatic time") {
            if (Build.VERSION.SDK_INT >= 30) {
                dpm.setAutoTimeEnabled(admin, true)
                dpm.setAutoTimeZoneEnabled(admin, true)
            } else {
                @Suppress("DEPRECATION") dpm.setAutoTimeRequired(admin, true)
            }
        }
        attempt("Always-on VPN") {
            if (dpm.getAlwaysOnVpnPackage(admin) != context.packageName) {
                dpm.setAlwaysOnVpnPackage(admin, context.packageName, false, null)
            }
        }
        val noDoh = Bundle().apply { putString("DnsOverHttpsMode", "off") }
        for (browser in CHROMIUM_BROWSERS) attempt("Encrypted DNS in $browser") {
            dpm.setApplicationRestrictions(admin, browser, noDoh)
        }
        attempt("Bypass apps") { dpm.setPackagesSuspended(admin, BypassApps.PACKAGES, true) }
        attempt("Gambling apps") { pauseGamblingApps(context, dpm, admin) }
        attempt("Uninstall block") { dpm.setUninstallBlocked(admin, context.packageName, true) }
        if (Build.VERSION.SDK_INT >= 30) {
            attempt("Force-stop block") { dpm.setUserControlDisabledPackages(admin, listOf(context.packageName)) }
        }
        if (Build.VERSION.SDK_INT >= 33) attempt("Notifications") { // So the "protected" notice can't be hidden.
            check(dpm.setPermissionGrantState(admin, context.packageName, NOTIFICATIONS, GRANTED)) { "refused" }
        }
    }

    /** Lifts every rule and gives up device owner. */
    fun remove(context: Context): List<String> = collectProblems { attempt ->
        val dpm = dpm(context)
        val admin = admin(context)

        for (restriction in RESTRICTIONS + UserManager.DISALLOW_DEBUGGING_FEATURES) {
            attempt(restriction) { dpm.clearUserRestriction(admin, restriction) }
        }
        attempt("Always-on VPN") { dpm.setAlwaysOnVpnPackage(admin, null, false, null) }
        for (browser in CHROMIUM_BROWSERS) attempt("Encrypted DNS in $browser") {
            dpm.setApplicationRestrictions(admin, browser, Bundle())
        }
        attempt("Bypass apps") { dpm.setPackagesSuspended(admin, BypassApps.PACKAGES, false) }
        attempt("Gambling apps") {
            dpm.setPackagesSuspended(admin, pausedApps(context).toTypedArray(), false)
            prefs(context).edit().remove(PAUSED).apply()
        }
        attempt("Uninstall block") { dpm.setUninstallBlocked(admin, context.packageName, false) }
        if (Build.VERSION.SDK_INT >= 30) {
            attempt("Force-stop block") { dpm.setUserControlDisabledPackages(admin, emptyList()) }
        }
        if (Build.VERSION.SDK_INT >= 33) attempt("Notifications") {
            dpm.setPermissionGrantState(admin, context.packageName, NOTIFICATIONS, DEFAULT)
        }
        @Suppress("DEPRECATION")
        attempt("Device owner") { dpm.clearDeviceOwnerApp(context.packageName) }
    }

    /** The gambling apps Strict paused. */
    fun pausedApps(context: Context): Set<String> = prefs(context).getStringSet(PAUSED, null).orEmpty()

    /** Pauses installed apps on the gambling app list, and lets go of any no longer on it. */
    private fun pauseGamblingApps(context: Context, dpm: DevicePolicyManager, admin: ComponentName) {
        val listed = context.packageManager.getInstalledApplications(0).map { it.packageName }
            .filter { it != context.packageName && GamblingApps.isListed(context, it) }.toSet()
        val dropped = pausedApps(context) - listed
        if (dropped.isNotEmpty()) dpm.setPackagesSuspended(admin, dropped.toTypedArray(), false)
        val failed = dpm.setPackagesSuspended(admin, listed.toTypedArray(), true).toSet()
        prefs(context).edit().putStringSet(PAUSED, listed - failed).apply()
    }

    /** Runs each step even if earlier ones fail, and returns what went wrong. */
    private fun collectProblems(steps: ((String, () -> Unit) -> Unit) -> Unit): List<String> {
        val problems = mutableListOf<String>()
        steps { what, step -> runCatching(step).onFailure { problems += "$what: ${it.message}" } }
        return problems
    }

    private const val NOTIFICATIONS = Manifest.permission.POST_NOTIFICATIONS
    private const val GRANTED = DevicePolicyManager.PERMISSION_GRANT_STATE_GRANTED
    private const val DEFAULT = DevicePolicyManager.PERMISSION_GRANT_STATE_DEFAULT

    private const val PAUSED = "paused_apps"
    private fun prefs(context: Context) = context.getSharedPreferences("policies", Context.MODE_PRIVATE)
    private fun dpm(context: Context) = context.getSystemService(DevicePolicyManager::class.java)
    private fun admin(context: Context) = ComponentName(context, AdminReceiver::class.java)
}
