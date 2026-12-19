package app.keeptomorrow.guard

import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class OffSwitchesTest {

    @Test
    fun watchesOnlyOffSwitchScreens() {
        assertTrue(OffSwitches.watches("com.android.settings", "com.android.settings.SubSettings"))
        assertTrue(OffSwitches.watches("com.android.vpndialogs", "com.android.vpndialogs.ManageDialog"))
        assertFalse(OffSwitches.watches("com.android.vpndialogs", "com.android.vpndialogs.ConfirmDialog"))
        assertTrue(OffSwitches.watches("com.google.android.packageinstaller", "com.android.packageinstaller.UninstallerActivity"))
        assertTrue(OffSwitches.watches("com.samsung.android.packageinstaller", "com.android.packageinstaller.uninstall.UninstallDialog"))
        assertFalse(OffSwitches.watches("com.google.android.packageinstaller", "com.android.packageinstaller.InstallInstalling"))
        assertFalse(OffSwitches.watches("com.android.chrome", "org.chromium.chrome.browser.ChromeTabbedActivity"))
    }

    @Test
    fun matchesExactHeadingsInSettingsAndPhrasingInDialogs() {
        assertTrue(OffSwitches.namesApp("KeepTomorrow", "KeepTomorrow", exact = true))
        assertTrue(OffSwitches.namesApp("  KeepTomorrow  ", "KeepTomorrow", exact = true))
        assertFalse(OffSwitches.namesApp("Do you want to uninstall KeepTomorrow?", "KeepTomorrow", exact = true))

        assertTrue(OffSwitches.namesApp("KeepTomorrow", "KeepTomorrow", exact = false))
        assertTrue(OffSwitches.namesApp("Do you want to uninstall KeepTomorrow?", "KeepTomorrow", exact = false))
        assertTrue(OffSwitches.namesApp("VPN is connected by KeepTomorrow", "KeepTomorrow", exact = false))
        assertFalse(OffSwitches.namesApp("Do you want to uninstall KeepTomorrowHelper?", "KeepTomorrow", exact = false))
        assertFalse(OffSwitches.namesApp("Do you want to uninstall Chrome?", "KeepTomorrow", exact = false))
        assertFalse(OffSwitches.namesApp(null, "KeepTomorrow", exact = false))
    }
}
