package app.keeptomorrow.ui

import android.Manifest
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Build
import android.provider.Settings
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.runtime.Composable
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import app.keeptomorrow.R
import app.keeptomorrow.setup.PairingNotification
import app.keeptomorrow.setup.PhoneSetup
import app.keeptomorrow.setup.PhoneSetup.Step

/** Makes the app device owner, one step per screen. The steps come from [PhoneSetup]. */
@Composable
fun PhoneSetupScreen(step: Step, refresh: () -> Unit, onBack: (() -> Unit)? = null) {
    val context = LocalContext.current
    val open = { action: String -> context.startActivity(Intent(action)) }
    val checkAgain = @Composable { OtherButton(stringResource(R.string.action_check_again), onClick = refresh) }

    when {
        Build.VERSION.SDK_INT < 30 -> Page(stringResource(R.string.phone_setup_needs_pc_title), onBack = onBack) {
            Paragraph(stringResource(R.string.phone_setup_needs_pc_body))
        }

        step == Step.NeedWifi -> Page(stringResource(R.string.phone_setup_wifi_title), onBack = onBack, buttons = {
            MainButton(stringResource(R.string.phone_setup_wifi_action)) { open(Settings.ACTION_WIFI_SETTINGS) }
            checkAgain()
        }) {
            Paragraph(stringResource(R.string.phone_setup_wifi_body))
        }

        step == Step.NeedDeveloperOptions -> Page(stringResource(R.string.phone_setup_dev_title), onBack = onBack, buttons = {
            MainButton(stringResource(R.string.phone_setup_dev_action)) { open(Settings.ACTION_DEVICE_INFO_SETTINGS) }
            checkAgain()
        }) {
            Paragraph(stringResource(R.string.phone_setup_dev_body))
            Steps(
                stringResource(R.string.phone_setup_dev_step1),
                stringResource(R.string.phone_setup_dev_step2),
                stringResource(R.string.phone_setup_dev_step3),
            )
        }

        step == Step.NeedWirelessDebugging -> Page(stringResource(R.string.phone_setup_wireless_title), onBack = onBack, buttons = {
            MainButton(stringResource(R.string.phone_setup_wireless_action)) { open(Settings.ACTION_APPLICATION_DEVELOPMENT_SETTINGS) }
            checkAgain()
        }) {
            Steps(
                stringResource(R.string.phone_setup_wireless_step1),
                stringResource(R.string.phone_setup_wireless_step2),
                stringResource(R.string.phone_setup_wireless_step3),
            )
            Paragraph(stringResource(R.string.phone_setup_wireless_body))
        }

        step == Step.WaitingForCode -> Page(stringResource(R.string.phone_setup_pair_title), onBack = onBack, buttons = {
            MainButton(stringResource(R.string.phone_setup_wireless_action)) { open(Settings.ACTION_APPLICATION_DEVELOPMENT_SETTINGS) }
            checkAgain()
        }) {
            Steps(
                stringResource(R.string.phone_setup_pair_step1),
                stringResource(R.string.phone_setup_pair_step2),
                stringResource(R.string.phone_setup_pair_step3),
            )
        }

        step is Step.NeedCleanup -> Page(stringResource(R.string.phone_setup_accounts_title), onBack = onBack, buttons = {
            MainButton(stringResource(R.string.phone_setup_accounts_action)) { open(Settings.ACTION_SYNC_SETTINGS) }
            checkAgain()
        }) {
            Paragraph(stringResource(R.string.phone_setup_accounts_body))
            Bullets(step.blockers.map { if (it.count > 1) "${it.label} (${it.count})" else it.label })
            Paragraph(stringResource(R.string.phone_setup_accounts_reassure))
        }

        step is Step.Failed -> Page(
            stringResource(R.string.phone_setup_failed_title),
            onBack = onBack,
            buttons = { MainButton(stringResource(R.string.action_try_again), onClick = refresh) },
        ) {
            Paragraph(step.reason)
        }

        else -> Page(stringResource(R.string.phone_setup_working_title), onBack = onBack) {
            CircularProgressIndicator()
            Paragraph((step as? Step.Working)?.what ?: stringResource(R.string.phone_setup_working_default))
        }
    }
}

@Composable
fun NotificationsScreen(refresh: () -> Unit, onBack: (() -> Unit)? = null) {
    val context = LocalContext.current
    val openSettings = {
        context.startActivity(Intent(Settings.ACTION_APP_NOTIFICATION_SETTINGS).putExtra(Settings.EXTRA_APP_PACKAGE, context.packageName))
    }
    val ask = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) {
        if (!PairingNotification.canShow(context)) openSettings() // Refused, or a channel is off: only Settings can help now.
        refresh()
    }
    Page(stringResource(R.string.notifications_title), onBack = onBack, buttons = {
        MainButton(stringResource(R.string.notifications_title)) {
            // The permission exists from Android 13. Without it to ask for, notifications were turned off in Settings.
            val canAsk = Build.VERSION.SDK_INT >= 33 &&
                context.checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED
            if (canAsk) ask.launch(Manifest.permission.POST_NOTIFICATIONS) else openSettings()
        }
    }) {
        Paragraph(stringResource(R.string.notifications_body1))
        Paragraph(stringResource(R.string.notifications_body2))
    }
}
