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
import app.keeptomorrow.setup.PairingNotification
import app.keeptomorrow.setup.PhoneSetup
import app.keeptomorrow.setup.PhoneSetup.Step

/** Makes the app device owner, one step per screen. The steps come from [PhoneSetup]. */
@Composable
fun PhoneSetupScreen(step: Step, refresh: () -> Unit, onBack: (() -> Unit)? = null) {
    val context = LocalContext.current
    val open = { action: String -> context.startActivity(Intent(action)) }
    val checkAgain = @Composable { OtherButton("Check again", onClick = refresh) }

    when {
        Build.VERSION.SDK_INT < 30 -> Page("This phone needs a computer", onBack = onBack) {
            Paragraph("Setting up without a computer needs Android 11 or newer. This phone has an older version.")
        }

        step == Step.NeedWifi -> Page("Connect to Wi-Fi", onBack = onBack, buttons = {
            MainButton("Open Wi-Fi settings") { open(Settings.ACTION_WIFI_SETTINGS) }
            checkAgain()
        }) {
            Paragraph("Setup uses an Android feature that only works on Wi-Fi. Any network will do, even one without internet.")
        }

        step == Step.NeedDeveloperOptions -> Page("Turn on developer options", onBack = onBack, buttons = {
            MainButton("Open phone info") { open(Settings.ACTION_DEVICE_INFO_SETTINGS) }
            checkAgain()
        }) {
            Paragraph("KeepTomorrow needs a hidden Android setting to protect itself.")
            Steps(
                "Tap \"Open phone info\".",
                "Tap \"Build number\" 7 times. On Samsung, tap \"Software information\" first.",
                "Enter your screen lock if asked, then come back here.",
            )
        }

        step == Step.NeedWirelessDebugging -> Page("Turn on Wireless debugging", onBack = onBack, buttons = {
            MainButton("Open developer options") { open(Settings.ACTION_APPLICATION_DEVELOPMENT_SETTINGS) }
            checkAgain()
        }) {
            Steps(
                "Tap \"Open developer options\".",
                "Find \"Wireless debugging\" and switch it on.",
                "Tap \"Allow\" for this network, then come back here.",
            )
            Paragraph("KeepTomorrow uses it once, to give itself the rights it needs. Once the lock is on, it's switched off.")
        }

        step == Step.WaitingForCode -> Page("Pair with a code", onBack = onBack, buttons = {
            MainButton("Open developer options") { open(Settings.ACTION_APPLICATION_DEVELOPMENT_SETTINGS) }
            checkAgain()
        }) {
            Steps(
                "Open \"Wireless debugging\" and tap \"Pair device with pairing code\".",
                "Pull down the notifications. On KeepTomorrow's, tap \"Enter pairing code\".",
                "Type the 6-digit code. Keep the code on screen until KeepTomorrow says \"Paired\".",
            )
        }

        step is Step.NeedCleanup -> Page("Remove accounts for now", onBack = onBack, buttons = {
            MainButton("Open accounts") { open(Settings.ACTION_SYNC_SETTINGS) }
            checkAgain()
        }) {
            Paragraph("Android only allows this setup while the phone has no accounts or extra users. Please remove these:")
            Bullets(step.blockers.map { if (it.count > 1) "${it.label} (${it.count})" else it.label })
            Paragraph("Your data stays in each account. You can sign in again right after setup.")
        }

        step is Step.Failed -> Page("That didn't work", onBack = onBack, buttons = { MainButton("Try again", onClick = refresh) }) {
            Paragraph(step.reason)
        }

        else -> Page("Setting up", onBack = onBack) {
            CircularProgressIndicator()
            Paragraph((step as? Step.Working)?.what ?: "One moment…")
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
    Page("Allow notifications", onBack = onBack, buttons = {
        MainButton("Allow notifications") {
            // The permission exists from Android 13. Without it to ask for, notifications were turned off in Settings.
            val canAsk = Build.VERSION.SDK_INT >= 33 &&
                context.checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED
            if (canAsk) ask.launch(Manifest.permission.POST_NOTIFICATIONS) else openSettings()
        }
    }) {
        Paragraph("During setup you'll type a code into a notification from KeepTomorrow.")
        Paragraph("Later, a notification shows that the phone is protected.")
    }
}
