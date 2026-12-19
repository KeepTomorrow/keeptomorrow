package app.keeptomorrow.ui

import android.app.Activity
import android.net.VpnService
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.input.KeyboardType
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LifecycleEventEffect
import app.keeptomorrow.BuildConfig
import app.keeptomorrow.alerts.AlertJob
import app.keeptomorrow.alerts.Alerts
import app.keeptomorrow.alerts.Trusted
import app.keeptomorrow.filter.Category
import app.keeptomorrow.filter.FilterVpnService
import app.keeptomorrow.filter.Reports
import app.keeptomorrow.guard.Guard
import app.keeptomorrow.lock.Lock
import app.keeptomorrow.lock.LockState
import app.keeptomorrow.lock.Policies
import app.keeptomorrow.lock.RestrictionLevel
import kotlinx.coroutines.launch

/** What the user sees while protected: level, extra categories, upgrade option and ways out. */
@Composable
fun HomeScreen(
    lock: LockState,
    onUnlock: () -> Unit,
    onUpgrade: () -> Unit = {},
    onRemoved: () -> Unit = {},
) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    var problems by remember { mutableStateOf(emptyList<String>()) }
    var enabled by remember { mutableStateOf(Category.enabled(context)) }
    var confirm by remember { mutableStateOf<Category?>(null) }
    var confirmTurnOff by remember { mutableStateOf(false) }
    var reporting by remember { mutableStateOf(false) }
    val filtering by FilterVpnService.active.collectAsState()
    val proxy by FilterVpnService.proxyBlocked.collectAsState()
    val privateDns by FilterVpnService.privateDnsHost.collectAsState()
    val needsUnlock = lock.level.requiresUnlock
    val needsVpnConsent = !lock.level.requiresDeviceOwner && VpnService.prepare(context) != null

    val vpnPermission = rememberLauncherForActivityResult(ActivityResultContracts.StartActivityForResult()) { result ->
        if (result.resultCode == Activity.RESULT_OK) {
            scope.launch { problems = io { Lock.reapply(context) } }
        }
    }

    LaunchedEffect(lock.level) { problems = io { Lock.reapply(context) } } // Also restarts the filter if needed.

    if (reporting) return ReportScreen { reporting = false }

    Page(
        when {
            problems.isNotEmpty() -> "Not fully protected"
            !filtering -> "Starting protection…"
            else -> "Protected"
        },
        buttons = {
            if (needsVpnConsent) {
                MainButton("Allow VPN access") {
                    VpnService.prepare(context)?.let { vpnPermission.launch(it) }
                }
            }
            if (lock.level == RestrictionLevel.LIGHT) {
                MainButton("Upgrade restriction level", onClick = onUpgrade)
                OtherButton("Turn off protection") { confirmTurnOff = true }
            } else {
                if (lock.level == RestrictionLevel.STANDARD && BuildConfig.SUPPORTS_STRICT) {
                    MainButton("Upgrade to Strict", onClick = onUpgrade)
                }
                OtherButton("Unlock options", onClick = onUnlock)
            }
            OtherButton("Report a wrongly blocked site") { reporting = true }
            Text( // So testers can tell which version they run.
                "Version ${BuildConfig.VERSION_NAME}",
                Modifier.align(Alignment.CenterHorizontally),
                color = MaterialTheme.colorScheme.onSurfaceVariant,
                style = MaterialTheme.typography.bodySmall,
            )
        },
    ) {
        Paragraph(
            if (filtering) "Gambling sites are blocked on this phone. Restriction level: ${levelTitle(lock.level)}."
            else "Restriction level: ${levelTitle(lock.level)}. If protection doesn't start within a minute, restart your phone.",
        )
        if (lock.level == RestrictionLevel.STANDARD && !BuildConfig.SUPPORTS_STRICT) {
            Paragraph("Strict (device-owner) mode isn't available in the Google Play edition. Learn more at keeptomorrow.app.")
        }
        if (problems.isNotEmpty()) {
            Text("Some protection is missing:", color = MaterialTheme.colorScheme.error)
            Bullets(problems)
        }
        if (proxy) Paragraph("A proxy is set for this network. KeepTomorrow blocks it, because it could skip the filter.")
        if (!lock.level.requiresDeviceOwner && privateDns != null) {
            Text(
                "Private DNS ($privateDns) is turned on in Android Settings. That can stop sites from loading or skip the filter. Set Private DNS to Automatic or Off.",
                color = MaterialTheme.colorScheme.error,
            )
        }
        if (lock.level.requiresDeviceOwner) PausedApps()
        if (BuildConfig.HAS_GUARD) AppGuard(lock)
        if (needsUnlock) TrustedPersonEmails()
        val categories = Category.available(context)
        if (categories.isNotEmpty()) {
            Heading("Also block")
            for (category in categories) {
                Toggle(category.title, category.description, on = category in enabled) { wantOn ->
                    if (wantOn) {
                        if (needsUnlock) confirm = category
                        else {
                            Category.set(context, category, on = true, approved = true)
                            FilterVpnService.send(context, FilterVpnService.ACTION_RELOAD)
                            enabled = Category.enabled(context)
                        }
                    } else if (!needsUnlock) {
                        Category.set(context, category, on = false, approved = true)
                        FilterVpnService.send(context, FilterVpnService.ACTION_RELOAD)
                        enabled = Category.enabled(context)
                    } else {
                        context.toast("Switching it off needs an unlock first.")
                    }
                }
            }
            Paragraph(
                if (needsUnlock) "Unlocking, downgrading or switching one off needs ${approvalBy(lock.mode)}."
                else "At Light level you can switch categories off, turn protection off, or upgrade anytime.",
            )
        } else {
            Paragraph(
                if (needsUnlock) "Unlocking or downgrading needs ${approvalBy(lock.mode)}."
                else "At Light level you can turn protection off or upgrade to a stricter level anytime.",
            )
        }
    }

    confirm?.let { category ->
        AlertDialog(
            onDismissRequest = { confirm = null },
            title = { Text("Block ${category.title}?") },
            text = { Text("Switching it off later needs ${approvalBy(lock.mode)}.") },
            confirmButton = {
                TextButton({
                    Category.set(context, category, on = true)
                    FilterVpnService.send(context, FilterVpnService.ACTION_RELOAD)
                    enabled = Category.enabled(context)
                    confirm = null
                }) { Text("Block") }
            },
            dismissButton = { TextButton({ confirm = null }) { Text("Cancel") } },
        )
    }

    if (confirmTurnOff) {
        AlertDialog(
            onDismissRequest = { confirmTurnOff = false },
            title = { Text("Turn off protection?") },
            text = { Text("Gambling sites won't be blocked anymore, and you can uninstall KeepTomorrow.") },
            confirmButton = {
                TextButton({
                    confirmTurnOff = false
                    scope.launch {
                        io {
                            Lock.remove(context)
                            Welcome.reset(context)
                        }
                        context.toast("Protection is off.")
                        onRemoved()
                    }
                }) { Text("Turn off") }
            },
            dismissButton = { TextButton({ confirmTurnOff = false }) { Text("Cancel") } },
        )
    }
}

/** Strict pauses installed gambling apps (Policies). */
@Composable
private fun PausedApps() {
    val paused = Policies.pausedApps(LocalContext.current).size
    if (paused > 0) Paragraph("$paused gambling ${if (paused == 1) "app is" else "apps are"} paused on this phone.")
}

/** The app guard's state, and a way to turn it on after the disclosure Google Play asks for. */
@Composable
private fun AppGuard(lock: LockState) {
    val context = LocalContext.current
    var on by remember { mutableStateOf(Guard.isOn(context)) }
    var asking by remember { mutableStateOf(false) }
    LifecycleEventEffect(Lifecycle.Event.ON_RESUME) { on = Guard.isOn(context) }
    Heading("App guard")
    Paragraph(
        when {
            !on -> "Off. Turn it on to close gambling apps as soon as they open."
            Guard.guardsOffSwitches(lock) -> "On. It closes gambling apps, and the screens that would turn KeepTomorrow off."
            else -> "On. It closes gambling apps as soon as they open."
        },
    )
    if (!on) OtherButton("Turn on the app guard") { asking = true }
    if (asking) {
        AlertDialog(
            onDismissRequest = { asking = false },
            title = { Text("Turn on the app guard?") },
            text = {
                Text(
                    "KeepTomorrow uses Android's Accessibility service to see which app opens. If it's a known " +
                        "gambling app, KeepTomorrow closes it. At Standard level it also closes the screens that " +
                        "would uninstall KeepTomorrow or turn off its VPN or the app guard, until you unlock.\n\n" +
                        "It reads only the name of the app that opens, and the text of those few settings screens. " +
                        "Nothing is stored or leaves your phone.\n\n" +
                        "Some banking apps block login while an Accessibility service is on. If yours does, leave " +
                        "the app guard off; website blocking still works without it.\n\nOn the next screen, turn on KeepTomorrow.",
                )
            },
            confirmButton = {
                TextButton({
                    asking = false
                    context.startActivity(Guard.settings())
                }) { Text("Agree") }
            },
            dismissButton = { TextButton({ asking = false }) { Text("Not now") } },
        )
    }
}

/** Whether the trusted person gets lock emails, if the user chose to email them. */
@Composable
private fun TrustedPersonEmails() {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val changes by Alerts.changes.collectAsState()
    val (email, trusted) = remember(changes) { Alerts.status(context) } ?: return
    // They may have confirmed while the app was in the background.
    LifecycleEventEffect(Lifecycle.Event.ON_RESUME) { if (trusted == Trusted.WAITING) AlertJob.soon(context) }
    Heading("Trusted person")
    Paragraph(
        when (trusted) {
            Trusted.SENDING -> "Emailing $email to ask them to confirm…"
            Trusted.WAITING -> "We emailed $email. Waiting for them to confirm."
            Trusted.CONFIRMED -> "$email gets lock emails."
            Trusted.STOPPED -> "$email doesn't get lock emails: they stopped them, or didn't confirm within 7 days."
            Trusted.LIMITED -> "Too many confirm emails were sent today. We'll try again tomorrow."
            Trusted.NOT_SENT -> "The email to $email couldn't be sent. We'll keep trying."
        },
    )
    if (trusted == Trusted.WAITING || trusted == Trusted.STOPPED) {
        OtherButton("Send the confirm email again") { scope.launch { io { Alerts.resend(context) } } }
    }
}

@Composable
private fun ReportScreen(onDone: () -> Unit) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    var input by remember { mutableStateOf("") }
    var sending by remember { mutableStateOf(false) }
    val domain = Reports.domainFrom(input)
    Page(
        "Report a wrongly blocked site",
        onBack = onDone,
        buttons = {
            MainButton("Send report", enabled = domain != null && !sending) {
                sending = true
                scope.launch {
                    val sent = io { Reports.send(domain!!) }
                    context.toast(if (sent) "Thank you. We'll check it." else "Couldn't send the report. Please try again later.")
                    onDone()
                }
            }
        },
    ) {
        Paragraph("Tell us which site is blocked by mistake, and we'll fix the list for everyone.")
        OutlinedTextField(
            input,
            onValueChange = { input = it },
            modifier = Modifier.fillMaxWidth(),
            label = { Text("Site, for example example.com") },
            singleLine = true,
            keyboardOptions = KeyboardOptions(autoCorrectEnabled = false, keyboardType = KeyboardType.Uri),
        )
        Paragraph("Only the site's name is sent, and our server doesn't keep IP addresses.")
    }
}
