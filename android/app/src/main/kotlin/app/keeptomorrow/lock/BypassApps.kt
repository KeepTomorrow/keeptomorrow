package app.keeptomorrow.lock

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import kotlin.concurrent.thread

/**
 * Apps that reach the internet around any DNS filter: Tor, and browsers with a built-in VPN.
 * While locked they're suspended, including right after someone installs one.
 */
class BypassApps(
    private val context: Context,
    private val onPackageAdded: (String) -> Unit = {},
) {
    private var receiver: BroadcastReceiver? = null

    /** Suspends newly installed bypass apps straight away. Call from a long-running component. */
    fun watch() {
        if (receiver != null) return
        receiver = object : BroadcastReceiver() {
            override fun onReceive(context: Context, intent: Intent) {
                val app = context.applicationContext
                val pkg = intent.data?.schemeSpecificPart
                val pending = goAsync()
                thread {
                    try {
                        Lock.reapply(app)
                        if (pkg != null) onPackageAdded(pkg)
                    } finally {
                        pending.finish()
                    }
                }
            }
        }
        val filter = IntentFilter(Intent.ACTION_PACKAGE_ADDED).apply { addDataScheme("package") }
        context.registerReceiver(receiver, filter, Context.RECEIVER_NOT_EXPORTED)
    }

    fun stopWatching() {
        receiver?.let { context.unregisterReceiver(it) }
        receiver = null
    }

    companion object {
        val PACKAGES = arrayOf(
            "org.torproject.torbrowser", // Tor Browser
            "org.torproject.android", // Orbot
            "com.psiphon3",
            "com.psiphon3.subscription",
            "com.opera.browser", // Built-in VPN
            "com.opera.browser.beta",
            "com.opera.gx",
            "com.aloha.browser", // Built-in VPN
        )
    }
}
