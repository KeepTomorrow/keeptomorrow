package app.keeptomorrow.guard

import android.accessibilityservice.AccessibilityService
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import android.view.accessibility.AccessibilityEvent
import android.widget.Toast
import app.keeptomorrow.filter.GamblingApps
import app.keeptomorrow.lock.LockState

/**
 * The app guard ([Guard]). It only looks at which app or screen just opened. Nothing is stored
 * or sent: a screen's text is read in memory, and only on the few screens [OffSwitches] watches.
 */
class GuardService : AccessibilityService() {
    private val main = Handler(Looper.getMainLooper())
    private var actedAt = 0L

    override fun onAccessibilityEvent(event: AccessibilityEvent) {
        if (event.eventType != AccessibilityEvent.TYPE_WINDOW_STATE_CHANGED) return
        val app = event.packageName?.toString() ?: return
        if (app == packageName || SystemClock.uptimeMillis() - actedAt < 1000) return // Once per screen.
        val lock = LockState.load(this)
        if (!lock.locked) return
        when {
            GamblingApps.isListed(this, app) -> act(GLOBAL_ACTION_HOME, "KeepTomorrow closed a gambling app.")
            Guard.guardsOffSwitches(lock) && OffSwitches.watches(app, event.className?.toString().orEmpty()) ->
                checkOffSwitch(app, 0)
        }
    }

    /** Some screens fill in just after they open, so it looks twice more. */
    private fun checkOffSwitch(app: String, attempt: Int) {
        if (!Guard.guardsOffSwitches(LockState.load(this))) return
        val root = rootInActiveWindow
        val label = applicationInfo.loadLabel(packageManager).toString()
        if (root?.packageName == app && OffSwitches.isOurs(app, label, root)) {
            act(GLOBAL_ACTION_BACK, "Turning off KeepTomorrow needs an unlock first.")
        } else if (attempt < 2) {
            main.postDelayed({ checkOffSwitch(app, attempt + 1) }, 500)
        }
    }

    private fun act(action: Int, message: String) {
        actedAt = SystemClock.uptimeMillis()
        main.removeCallbacksAndMessages(null)
        performGlobalAction(action)
        Toast.makeText(this, message, Toast.LENGTH_SHORT).show()
    }

    // Just turned on, the user is still on the guard's own page: let them leave it in peace.
    override fun onServiceConnected() {
        actedAt = SystemClock.uptimeMillis() + 2000
    }

    override fun onInterrupt() {}

    override fun onDestroy() {
        main.removeCallbacksAndMessages(null)
        super.onDestroy()
    }
}
