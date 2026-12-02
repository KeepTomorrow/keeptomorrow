package app.keeptomorrow.ui

import androidx.compose.runtime.Composable
import androidx.compose.runtime.MutableState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.platform.LocalContext
import app.keeptomorrow.lock.LockState
import app.keeptomorrow.lock.Policies
import app.keeptomorrow.setup.PairingNotification
import app.keeptomorrow.setup.PhoneSetup

/**
 * Picks the screen from the phone's state: welcome, phone setup, lock setup, or the locked app.
 * [tick] changes whenever that state may have changed; [refresh] asks for a new tick.
 */
@Composable
fun App(tick: Int, approved: MutableState<Boolean>, refresh: () -> Unit) {
    val context = LocalContext.current
    val welcomed = remember(tick) { Welcome.isDone(context) }
    val owner = remember(tick) { Policies.isOwner(context) }
    val lock = remember(tick) { LockState.load(context) }
    val noNotifications = remember(tick) { !PairingNotification.canShow(context) }
    var unlocking by remember { mutableStateOf(false) }
    when {
        !welcomed -> WelcomeScreen { Welcome.done(context); refresh() }
        !owner && noNotifications -> NotificationsScreen(refresh)
        !owner -> PhoneSetupScreen(PhoneSetup.step, refresh)
        !lock.locked -> LockSetupScreen(onLocked = refresh)
        unlocking -> UnlockScreen(lock, approved, refresh) { unlocking = false }
        else -> HomeScreen(lock) { unlocking = true }
    }
}
