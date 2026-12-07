package app.keeptomorrow.ui

import androidx.compose.material3.AlertDialog
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.MutableState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.platform.LocalContext
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LifecycleEventEffect
import app.keeptomorrow.alerts.Alerts
import app.keeptomorrow.filter.Category
import app.keeptomorrow.lock.Lock
import app.keeptomorrow.lock.LockState
import app.keeptomorrow.lock.RestrictionLevel
import app.keeptomorrow.lock.Unlock
import app.keeptomorrow.lock.UnlockMode
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import java.text.DateFormat
import java.util.Date

/** The ways out: the trusted person's PIN, the waiting period, and what an unlock allows. */
@Composable
fun UnlockScreen(lock: LockState, approved: MutableState<Boolean>, refresh: () -> Unit, onBack: () -> Unit) {
    val context = LocalContext.current
    val now by produceState(System.currentTimeMillis()) {
        while (true) {
            delay(30_000)
            value = System.currentTimeMillis()
        }
    }
    val lapsed = Unlock.hasLapsed(lock, now)
    LaunchedEffect(lapsed) {
        if (!lapsed) return@LaunchedEffect
        io { Lock.cancelUnlockRequest(context) }
        context.toast("Your unlock wasn't used within ${Unlock.OPEN_DAYS} days, so it lapsed.")
        refresh()
    }

    if (approved.value || Unlock.isReady(lock, now)) {
        return Unlocked(lock, refresh) {
            approved.value = false
            onBack()
        }
    }
    Page("Unlock", onBack = onBack) {
        if (lock.mode == UnlockMode.TRUSTED_PERSON) {
            PinEntry { approved.value = true }
            Heading("Can't reach your trusted person?")
        }
        WaitingPeriod(lock, now, refresh)
    }
}

@Composable
private fun PinEntry(onRight: () -> Unit) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    var pin by remember { mutableStateOf("") }
    var message by remember { mutableStateOf<String?>(null) }
    var checking by remember { mutableStateOf(false) }
    var visit by remember { mutableIntStateOf(0) } // Ends when the app is left, and with it any approval.
    LifecycleEventEffect(Lifecycle.Event.ON_PAUSE) { visit++ }
    Heading("Trusted person")
    PinField(pin, "PIN") { pin = it }
    message?.let { Text(it, color = MaterialTheme.colorScheme.error) }
    MainButton("Unlock", enabled = pin.isNotEmpty() && !checking) {
        checking = true // One try at a time.
        val typedIn = visit
        scope.launch {
            when (val result = io { Lock.tryPin(context, pin) }) {
                Unlock.PinResult.Ok -> if (visit == typedIn) onRight() // Not if the app was left meanwhile.
                Unlock.PinResult.Wrong -> message = "Wrong PIN."
                is Unlock.PinResult.TryLater -> message = "Too many wrong tries. Try again in ${duration(result.ms)}."
            }
            pin = ""
            checking = false
        }
    }
}

@Composable
private fun WaitingPeriod(lock: LockState, now: Long, refresh: () -> Unit) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val readyAt = Unlock.readyAt(lock)
    if (readyAt == null) {
        Paragraph(
            "Ask for an unlock. It opens in ${Unlock.waitingDays(lock.mode)} days, " +
                "then stays open for ${Unlock.OPEN_DAYS} days.",
        )
        OtherButton("Ask for an unlock") { scope.launch { io { Lock.requestUnlock(context) }; refresh() } }
    } else {
        val date = DateFormat.getDateTimeInstance(DateFormat.LONG, DateFormat.SHORT).format(Date(readyAt))
        Paragraph("You asked for an unlock. It opens in ${duration(readyAt - now)}, on $date.")
        OtherButton("Cancel the request") { scope.launch { io { Lock.cancelUnlockRequest(context) }; refresh() } }
    }
}

/** One approved action, then the app locks again. A waiting-period unlock is used up by it. */
@Composable
private fun Unlocked(lock: LockState, refresh: () -> Unit, onDone: () -> Unit) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    var busy by remember { mutableStateOf(false) }
    var confirmRemove by remember { mutableStateOf(false) }
    var changing by remember { mutableStateOf(false) } // Kept here, so it ends with the unlock.
    var downgrading by remember { mutableStateOf(false) }
    if (changing) return LockSetupScreen(level = lock.level, onCancel = onDone) { onDone(); refresh() }
    if (downgrading) {
        val maxLevel = RestrictionLevel.entries[lock.level.ordinal - 1]
        var picked by remember { mutableStateOf(maxLevel) }
        return Page(
            "Change restriction level",
            onBack = { if (!busy) downgrading = false },
            buttons = {
                MainButton("Switch to ${levelTitle(picked)}", enabled = !busy) {
                    busy = true
                    scope.launch {
                        val problems = io { Lock.downgrade(context, picked) }
                        context.toast(if (problems.isEmpty()) "Switched to ${levelTitle(picked)}." else problems.joinToString("\n"))
                        onDone()
                        refresh()
                    }
                }
            },
        ) {
            Paragraph("Choose a lighter level. After this change, KeepTomorrow locks again (or switches to Light filter mode).")
            LevelPicker(selected = picked, maxLevel = maxLevel) { picked = it }
        }
    }
    val run = { done: String, work: () -> List<String> ->
        busy = true
        scope.launch {
            val problems = io(work)
            context.toast(if (problems.isEmpty()) done else problems.joinToString("\n"))
            onDone()
            refresh()
        }
    }
    // Back waits for a running action: leaving would skip the refresh that shows the unlock is used up.
    Page("Unlocked", onBack = { if (!busy) onDone() }) {
        Paragraph("Choose one thing to do. After that, KeepTomorrow locks again.")
        if (lock.level.requiresDeviceOwner) {
            OtherButton("Allow developer options for 1 hour", enabled = !busy) {
                run("Developer options are allowed for 1 hour.") { Lock.allowMaintenance(context) }
            }
        }
        if (Category.enabled(context).isNotEmpty()) {
            OtherButton("Switch off the extra categories", enabled = !busy) {
                run("Extra categories are off.") { Lock.clearCategories(context); emptyList() }
            }
        }
        if (lock.level.ordinal > 0) {
            OtherButton("Change restriction level", enabled = !busy) { downgrading = true }
        }
        OtherButton("Change who can unlock it", enabled = !busy) { changing = true }
        OtherButton("Remove the lock", enabled = !busy) { confirmRemove = true }
    }

    if (confirmRemove) {
        AlertDialog(
            onDismissRequest = { confirmRemove = false },
            title = { Text("Remove the lock?") },
            text = { Text("Gambling sites won't be blocked anymore, and KeepTomorrow can be uninstalled.") },
            confirmButton = {
                TextButton({
                    confirmRemove = false
                    run("The lock is removed. You can uninstall KeepTomorrow now.") {
                        val problems = Lock.remove(context)
                        Welcome.reset(context) // Start from the beginning next time.
                        // The server emails the trusted person. Uninstalling before it heard of it would stop that.
                        if (runCatching { Alerts.sync(context) }.isSuccess) problems
                        else problems + "Keep KeepTomorrow installed until it's online, so your trusted person is told."
                    }
                }) { Text("Remove") }
            },
            dismissButton = { TextButton({ confirmRemove = false }) { Text("Cancel") } },
        )
    }
}
