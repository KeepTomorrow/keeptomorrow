package app.keeptomorrow.guard

import android.view.accessibility.AccessibilityNodeInfo

/**
 * Recognises the screens that would switch KeepTomorrow off: its own pages in Settings (App info,
 * VPN, Accessibility), the uninstall dialog and the VPN's disconnect dialog. Only screens about
 * KeepTomorrow itself: never another app's settings, and never a list that merely includes us, such
 * as the Accessibility page, which people with disabilities need.
 */
internal object OffSwitches {
    private const val SETTINGS = "com.android.settings"
    private const val VPN_DIALOGS = "com.android.vpndialogs"
    private const val MAX_NODES = 400

    /** Which screens to look at. Never the VPN's consent dialog or an install dialog: they turn protection on. */
    fun watches(app: String, screen: String) = when {
        app == SETTINGS -> true
        app == VPN_DIALOGS -> screen.endsWith(".ManageDialog") // Disconnect, on Android 10 and 11.
        app.endsWith(".packageinstaller") -> "uninstall" in screen.lowercase()
        else -> false
    }

    /** Dialogs only ever show one app, so naming us is enough. A Settings page must have us as its heading. */
    fun isOurs(app: String, label: String, root: AccessibilityNodeInfo): Boolean {
        val exact = app == SETTINGS
        val named = find(root) {
            namesApp(it.text?.toString(), label, exact) || namesApp(it.contentDescription?.toString(), label, exact)
        }
        return if (exact) named.any { !inListRow(it) } else named.isNotEmpty()
    }

    /**
     * On Settings pages, match the exact heading only so list rows or prose never trigger.
     * On uninstall or VPN disconnect dialogs, match OEM phrasing like "Do you want to uninstall KeepTomorrow?".
     */
    internal fun namesApp(text: String?, label: String, exact: Boolean): Boolean {
        val value = text?.trim() ?: return false
        if (exact) return value == label
        if (value == label) return true
        var from = 0
        while (true) {
            val at = value.indexOf(label, from)
            if (at < 0) return false
            val beforeOk = at == 0 || !value[at - 1].isLetterOrDigit()
            val end = at + label.length
            val afterOk = end == value.length || !value[end].isLetterOrDigit()
            if (beforeOk && afterOk) return true
            from = at + 1
        }
    }

    /** A row someone taps in a list, like ours in the list of apps. */
    private fun inListRow(node: AccessibilityNodeInfo): Boolean {
        var current: AccessibilityNodeInfo? = node
        repeat(8) {
            if (current?.isClickable == true) return true
            current = current?.parent ?: return false
        }
        return false
    }

    private fun find(root: AccessibilityNodeInfo, match: (AccessibilityNodeInfo) -> Boolean): List<AccessibilityNodeInfo> {
        val found = mutableListOf<AccessibilityNodeInfo>()
        val queue = ArrayDeque(listOf(root))
        var seen = 0
        while (queue.isNotEmpty() && seen++ < MAX_NODES) {
            val node = queue.removeFirst()
            if (match(node)) found += node
            for (i in 0 until node.childCount) node.getChild(i)?.let(queue::addLast)
        }
        return found
    }
}
