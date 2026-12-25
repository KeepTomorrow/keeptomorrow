package app.keeptomorrow.setup

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.RemoteInput
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.graphics.drawable.Icon
import app.keeptomorrow.MainActivity
import app.keeptomorrow.R

/**
 * Asks for the pairing code in a notification, so the user can type it while the "Pair device"
 * dialog stays open in Settings (leaving Settings would cancel the pairing).
 */
object PairingNotification {
    private const val CHANNEL = "setup"
    private const val ID = 1
    const val KEY_CODE = "code"

    fun show(context: Context) {
        val reply = PendingIntent.getBroadcast(
            context, 0, Intent(context, PairingCodeReceiver::class.java),
            PendingIntent.FLAG_MUTABLE or PendingIntent.FLAG_UPDATE_CURRENT, // Mutable so the reply text can be added.
        )
        val enterCode = Notification.Action.Builder(
            Icon.createWithResource(context, android.R.drawable.ic_menu_edit),
            context.getString(R.string.notice_pair_action),
            reply,
        ).addRemoteInput(RemoteInput.Builder(KEY_CODE).setLabel(context.getString(R.string.notice_pair_input_label)).build()).build()
        manager(context).notify(ID, builder(context)
            .setContentTitle(context.getString(R.string.notice_pair_title))
            .setContentText(context.getString(R.string.notice_pair_text))
            .addAction(enterCode)
            .setOngoing(true)
            .setOnlyAlertOnce(true) // Each check re-posts it; repeated alerts trigger Android's notification cooldown.
            .build())
    }

    /** Replaces the code request. Android 15+ keeps a replied-to notification until the app updates it. */
    fun paired(context: Context) {
        manager(context).notify(ID, builder(context)
            .setContentTitle(context.getString(R.string.notice_paired_title))
            .setContentText(context.getString(R.string.notice_paired_text))
            .setContentIntent(MainActivity.open(context))
            .setAutoCancel(true)
            .build())
    }

    fun cancel(context: Context) = context.getSystemService(NotificationManager::class.java).cancel(ID)

    /** Whether the code request would show: the user may have turned off our notifications, or just this one. */
    fun canShow(context: Context): Boolean {
        val manager = context.getSystemService(NotificationManager::class.java)
        return canShow(manager.areNotificationsEnabled(), manager.getNotificationChannel(CHANNEL)?.importance)
    }

    /** Android 13+ counts a missing permission as [appOn] false. A channel not made yet will be made on. */
    internal fun canShow(appOn: Boolean, importance: Int?) = appOn && importance != NotificationManager.IMPORTANCE_NONE

    private fun builder(context: Context) =
        Notification.Builder(context, CHANNEL).setSmallIcon(R.drawable.ic_notification)

    private fun manager(context: Context) = context.getSystemService(NotificationManager::class.java).apply {
        createNotificationChannel(NotificationChannel(CHANNEL, context.getString(R.string.channel_setup), NotificationManager.IMPORTANCE_HIGH))
    }
}

class PairingCodeReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        val code = RemoteInput.getResultsFromIntent(intent)?.getCharSequence(PairingNotification.KEY_CODE) ?: return
        PhoneSetup.onPairingCode(context, code.toString())
    }
}
