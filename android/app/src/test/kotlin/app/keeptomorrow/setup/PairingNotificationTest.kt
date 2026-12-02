package app.keeptomorrow.setup

import android.app.NotificationManager.IMPORTANCE_HIGH
import android.app.NotificationManager.IMPORTANCE_LOW
import android.app.NotificationManager.IMPORTANCE_NONE
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class PairingNotificationTest {

    @Test
    fun showsUnlessOurNotificationsOrTheSetupOnesAreOff() {
        assertTrue(PairingNotification.canShow(appOn = true, importance = null)) // First setup: no channel yet.
        assertTrue(PairingNotification.canShow(appOn = true, importance = IMPORTANCE_LOW)) // Made silent: still in the shade.
        assertFalse(PairingNotification.canShow(appOn = true, importance = IMPORTANCE_NONE)) // Only "Setup" turned off.
        assertFalse(PairingNotification.canShow(appOn = false, importance = IMPORTANCE_HIGH)) // All off, or not allowed on 13+.
    }
}
