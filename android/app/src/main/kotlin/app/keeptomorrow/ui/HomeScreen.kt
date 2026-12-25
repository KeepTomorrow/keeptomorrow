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
import androidx.compose.ui.platform.LocalResources
import androidx.compose.ui.res.pluralStringResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.input.KeyboardType
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LifecycleEventEffect
import app.keeptomorrow.BuildConfig
import app.keeptomorrow.R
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
    val resources = LocalResources.current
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
        stringResource(
            when {
                problems.isNotEmpty() -> R.string.home_title_problems
                !filtering -> R.string.home_title_starting
                else -> R.string.home_title_protected
            },
        ),
        buttons = {
            if (needsVpnConsent) {
                MainButton(stringResource(R.string.home_allow_vpn)) {
                    VpnService.prepare(context)?.let { vpnPermission.launch(it) }
                }
            }
            if (lock.level == RestrictionLevel.LIGHT) {
                MainButton(stringResource(R.string.home_upgrade_level), onClick = onUpgrade)
                OtherButton(stringResource(R.string.home_turn_off)) { confirmTurnOff = true }
            } else {
                if (lock.level == RestrictionLevel.STANDARD && BuildConfig.SUPPORTS_STRICT) {
                    MainButton(stringResource(R.string.home_upgrade_strict), onClick = onUpgrade)
                }
                OtherButton(stringResource(R.string.home_unlock_options), onClick = onUnlock)
            }
            OtherButton(stringResource(R.string.home_report_site)) { reporting = true }
            Text( // So testers can tell which version they run.
                stringResource(R.string.label_version, BuildConfig.VERSION_NAME),
                Modifier.align(Alignment.CenterHorizontally),
                color = MaterialTheme.colorScheme.onSurfaceVariant,
                style = MaterialTheme.typography.bodySmall,
            )
        },
    ) {
        Paragraph(
            stringResource(
                if (filtering) R.string.home_status_filtering else R.string.home_status_starting,
                levelTitle(lock.level),
            ),
        )
        if (lock.level == RestrictionLevel.STANDARD && !BuildConfig.SUPPORTS_STRICT) {
            Paragraph(stringResource(R.string.home_play_strict_note))
        }
        if (problems.isNotEmpty()) {
            Text(stringResource(R.string.home_problems_heading), color = MaterialTheme.colorScheme.error)
            Bullets(problems)
        }
        if (proxy) Paragraph(stringResource(R.string.home_proxy_warning))
        if (!lock.level.requiresDeviceOwner && privateDns != null) {
            Text(
                stringResource(R.string.home_private_dns_warning, privateDns!!),
                color = MaterialTheme.colorScheme.error,
            )
        }
        if (lock.level.requiresDeviceOwner) PausedApps()
        if (BuildConfig.HAS_GUARD) AppGuard(lock)
        if (needsUnlock) TrustedPersonEmails()
        val categories = Category.available(context)
        if (categories.isNotEmpty()) {
            Heading(stringResource(R.string.home_also_block))
            for (category in categories) {
                Toggle(category.title(context), category.description(context), on = category in enabled) { wantOn ->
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
                        context.toast(resources.getString(R.string.home_category_locked_toast))
                    }
                }
            }
            Paragraph(
                if (needsUnlock) stringResource(R.string.home_categories_locked_note, approvalBy(lock.mode))
                else stringResource(R.string.home_categories_light_note),
            )
        } else {
            Paragraph(
                if (needsUnlock) stringResource(R.string.home_locked_note, approvalBy(lock.mode))
                else stringResource(R.string.home_light_note),
            )
        }
    }

    confirm?.let { category ->
        AlertDialog(
            onDismissRequest = { confirm = null },
            title = { Text(stringResource(R.string.home_confirm_category_title, category.title(context))) },
            text = { Text(stringResource(R.string.home_confirm_category_text, approvalBy(lock.mode))) },
            confirmButton = {
                TextButton({
                    Category.set(context, category, on = true)
                    FilterVpnService.send(context, FilterVpnService.ACTION_RELOAD)
                    enabled = Category.enabled(context)
                    confirm = null
                }) { Text(stringResource(R.string.action_block)) }
            },
            dismissButton = { TextButton({ confirm = null }) { Text(stringResource(R.string.action_cancel)) } },
        )
    }

    if (confirmTurnOff) {
        AlertDialog(
            onDismissRequest = { confirmTurnOff = false },
            title = { Text(stringResource(R.string.home_turn_off_title)) },
            text = { Text(stringResource(R.string.home_turn_off_text)) },
            confirmButton = {
                TextButton({
                    confirmTurnOff = false
                    scope.launch {
                        io {
                            Lock.remove(context)
                            Welcome.reset(context)
                        }
                        context.toast(resources.getString(R.string.home_turn_off_done))
                        onRemoved()
                    }
                }) { Text(stringResource(R.string.action_turn_off)) }
            },
            dismissButton = { TextButton({ confirmTurnOff = false }) { Text(stringResource(R.string.action_cancel)) } },
        )
    }
}

/** Strict pauses installed gambling apps (Policies). */
@Composable
private fun PausedApps() {
    val paused = Policies.pausedApps(LocalContext.current).size
    if (paused > 0) Paragraph(pluralStringResource(R.plurals.paused_gambling_apps, paused, paused))
}

/** The app guard's state, and a way to turn it on after the disclosure Google Play asks for. */
@Composable
private fun AppGuard(lock: LockState) {
    val context = LocalContext.current
    var on by remember { mutableStateOf(Guard.isOn(context)) }
    var asking by remember { mutableStateOf(false) }
    LifecycleEventEffect(Lifecycle.Event.ON_RESUME) { on = Guard.isOn(context) }
    Heading(stringResource(R.string.guard_heading))
    Paragraph(
        stringResource(
            when {
                !on -> R.string.guard_state_off
                Guard.guardsOffSwitches(lock) -> R.string.guard_state_on_switches
                else -> R.string.guard_state_on_apps
            },
        ),
    )
    if (!on) OtherButton(stringResource(R.string.guard_turn_on)) { asking = true }
    if (asking) {
        AlertDialog(
            onDismissRequest = { asking = false },
            title = { Text(stringResource(R.string.guard_dialog_title)) },
            text = { Text(stringResource(R.string.guard_dialog_text)) },
            confirmButton = {
                TextButton({
                    asking = false
                    context.startActivity(Guard.settings())
                }) { Text(stringResource(R.string.action_agree)) }
            },
            dismissButton = { TextButton({ asking = false }) { Text(stringResource(R.string.action_not_now)) } },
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
    Heading(stringResource(R.string.trusted_heading))
    Paragraph(
        when (trusted) {
            Trusted.SENDING -> stringResource(R.string.trusted_sending, email)
            Trusted.WAITING -> stringResource(R.string.trusted_waiting, email)
            Trusted.CONFIRMED -> stringResource(R.string.trusted_confirmed, email)
            Trusted.STOPPED -> stringResource(R.string.trusted_stopped, email)
            Trusted.LIMITED -> stringResource(R.string.trusted_limited)
            Trusted.NOT_SENT -> stringResource(R.string.trusted_not_sent, email)
        },
    )
    if (trusted == Trusted.WAITING || trusted == Trusted.STOPPED) {
        OtherButton(stringResource(R.string.trusted_resend)) { scope.launch { io { Alerts.resend(context) } } }
    }
}

@Composable
private fun ReportScreen(onDone: () -> Unit) {
    val context = LocalContext.current
    val resources = LocalResources.current
    val scope = rememberCoroutineScope()
    var input by remember { mutableStateOf("") }
    var sending by remember { mutableStateOf(false) }
    val domain = Reports.domainFrom(input)
    Page(
        stringResource(R.string.report_title),
        onBack = onDone,
        buttons = {
            MainButton(stringResource(R.string.report_send), enabled = domain != null && !sending) {
                sending = true
                scope.launch {
                    val sent = io { Reports.send(domain!!) }
                    context.toast(resources.getString(if (sent) R.string.report_sent else R.string.report_failed))
                    onDone()
                }
            }
        },
    ) {
        Paragraph(stringResource(R.string.report_intro))
        OutlinedTextField(
            input,
            onValueChange = { input = it },
            modifier = Modifier.fillMaxWidth(),
            label = { Text(stringResource(R.string.report_field_label)) },
            singleLine = true,
            keyboardOptions = KeyboardOptions(autoCorrectEnabled = false, keyboardType = KeyboardType.Uri),
        )
        Paragraph(stringResource(R.string.report_privacy))
    }
}
