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
import androidx.compose.ui.platform.LocalResources
import androidx.compose.ui.res.stringResource
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LifecycleEventEffect
import app.keeptomorrow.R
import app.keeptomorrow.alerts.Alerts
import app.keeptomorrow.filter.Category
import app.keeptomorrow.filter.CustomDomains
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
    val resources = LocalResources.current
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
        context.toast(resources.getString(R.string.unlock_lapsed, Unlock.OPEN_DAYS))
        refresh()
    }

    if (approved.value || Unlock.isReady(lock, now)) {
        return Unlocked(lock, refresh) {
            approved.value = false
            onBack()
        }
    }
    var helpOpen by remember { mutableStateOf(false) }
    Page(stringResource(R.string.unlock_title), onBack = onBack) {
        if (lock.mode == UnlockMode.TRUSTED_PERSON) {
            PinEntry { approved.value = true }
            Heading(stringResource(R.string.unlock_cant_reach))
        }
        WaitingPeriod(lock, now, refresh)
        OtherButton(stringResource(R.string.unlock_help)) { helpOpen = true }
    }
    if (helpOpen) HelpDialog { helpOpen = false }
}

@Composable
private fun PinEntry(onRight: () -> Unit) {
    val context = LocalContext.current
    val resources = LocalResources.current
    val scope = rememberCoroutineScope()
    var pin by remember { mutableStateOf("") }
    var message by remember { mutableStateOf<String?>(null) }
    var checking by remember { mutableStateOf(false) }
    var visit by remember { mutableIntStateOf(0) } // Ends when the app is left, and with it any approval.
    LifecycleEventEffect(Lifecycle.Event.ON_PAUSE) { visit++ }
    Heading(stringResource(R.string.trusted_heading))
    PinField(pin, stringResource(R.string.label_pin)) { pin = it }
    message?.let { Text(it, color = MaterialTheme.colorScheme.error) }
    MainButton(stringResource(R.string.action_unlock), enabled = pin.isNotEmpty() && !checking) {
        checking = true // One try at a time.
        val typedIn = visit
        scope.launch {
            when (val result = io { Lock.tryPin(context, pin) }) {
                Unlock.PinResult.Ok -> if (visit == typedIn) onRight() // Not if the app was left meanwhile.
                Unlock.PinResult.Wrong -> message = resources.getString(R.string.unlock_wrong_pin)
                is Unlock.PinResult.TryLater -> message = resources.getString(R.string.unlock_try_later, duration(context, result.ms))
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
        Paragraph(stringResource(R.string.unlock_wait_intro, Unlock.waitingDays(lock.mode), Unlock.OPEN_DAYS))
        OtherButton(stringResource(R.string.unlock_request)) { scope.launch { io { Lock.requestUnlock(context) }; refresh() } }
    } else {
        val date = DateFormat.getDateTimeInstance(DateFormat.LONG, DateFormat.SHORT).format(Date(readyAt))
        Paragraph(stringResource(R.string.unlock_pending, duration(context, readyAt - now), date))
        OtherButton(stringResource(R.string.unlock_cancel_request)) { scope.launch { io { Lock.cancelUnlockRequest(context) }; refresh() } }
    }
}

/** One approved action, then the app locks again. A waiting-period unlock is used up by it. */
@Composable
private fun Unlocked(lock: LockState, refresh: () -> Unit, onDone: () -> Unit) {
    val context = LocalContext.current
    val resources = LocalResources.current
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
            stringResource(R.string.unlocked_change_level),
            onBack = { if (!busy) downgrading = false },
            buttons = {
                MainButton(stringResource(R.string.unlocked_downgrade_action, levelTitle(picked)), enabled = !busy) {
                    busy = true
                    scope.launch {
                        val problems = io { Lock.downgrade(context, picked) }
                        context.toast(
                            if (problems.isEmpty()) resources.getString(R.string.unlocked_downgrade_done, levelTitle(context, picked))
                            else problems.joinToString("\n"),
                        )
                        onDone()
                        refresh()
                    }
                }
            },
        ) {
            Paragraph(stringResource(R.string.unlocked_downgrade_intro))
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
    Page(stringResource(R.string.unlocked_title), onBack = { if (!busy) onDone() }) {
        Paragraph(stringResource(R.string.unlocked_intro))
        if (lock.level.requiresDeviceOwner) {
            OtherButton(stringResource(R.string.unlocked_maintenance), enabled = !busy) {
                run(resources.getString(R.string.unlocked_maintenance_done)) { Lock.allowMaintenance(context) }
            }
        }
        if (Category.enabled(context).isNotEmpty()) {
            OtherButton(stringResource(R.string.unlocked_clear_categories), enabled = !busy) {
                run(resources.getString(R.string.unlocked_clear_categories_done)) { Lock.clearCategories(context); emptyList() }
            }
        }
        if (CustomDomains.all(context).isNotEmpty()) {
            OtherButton(stringResource(R.string.unlocked_clear_custom_sites), enabled = !busy) {
                run(resources.getString(R.string.unlocked_clear_custom_sites_done)) { Lock.clearCustomDomains(context); emptyList() }
            }
        }
        if (lock.level.ordinal > 0) {
            OtherButton(stringResource(R.string.unlocked_change_level), enabled = !busy) { downgrading = true }
        }
        OtherButton(stringResource(R.string.unlocked_change_mode), enabled = !busy) { changing = true }
        OtherButton(stringResource(R.string.unlocked_remove), enabled = !busy) { confirmRemove = true }
    }

    if (confirmRemove) {
        AlertDialog(
            onDismissRequest = { confirmRemove = false },
            title = { Text(stringResource(R.string.unlocked_remove_title)) },
            text = { Text(stringResource(R.string.unlocked_remove_text)) },
            confirmButton = {
                TextButton({
                    confirmRemove = false
                    run(resources.getString(R.string.unlocked_remove_done)) {
                        val problems = Lock.remove(context)
                        Welcome.reset(context) // Start from the beginning next time.
                        // The server emails the trusted person. Uninstalling before it heard of it would stop that.
                        if (runCatching { Alerts.sync(context) }.isSuccess) problems
                        else problems + resources.getString(R.string.unlocked_remove_keep_online)
                    }
                }) { Text(stringResource(R.string.action_remove)) }
            },
            dismissButton = { TextButton({ confirmRemove = false }) { Text(stringResource(R.string.action_cancel)) } },
        )
    }
}
