package app.keeptomorrow.filter

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.content.Context
import app.keeptomorrow.MainActivity
import app.keeptomorrow.R

/**
 * The ongoing notification while the filter runs. Whoever uses the phone can always see that
 * KeepTomorrow is on, so nobody can put it on someone else's phone in secret.
 */
object ProtectionNotice {
    const val ID = 2 // 1 is the setup notification.
    private const val STOPPED_ID = 3
    private const val CHANNEL = "protection"
    private const val ALERT_CHANNEL = "protection_alerts"

    fun build(context: Context): Notification {
        context.getSystemService(NotificationManager::class.java).createNotificationChannel(
            NotificationChannel(CHANNEL, context.getString(R.string.channel_protection), NotificationManager.IMPORTANCE_LOW),
        )
        return Notification.Builder(context, CHANNEL)
            .setSmallIcon(R.drawable.ic_notification)
            .setContentTitle(context.getString(R.string.notice_on_title))
            .setContentText(context.getString(R.string.notice_on_text))
            .setContentIntent(MainActivity.open(context))
            .setOngoing(true)
            .build()
    }

    /** Warns the user if protection couldn't restart (for example, VPN permission was revoked). */
    fun showStopped(context: Context) {
        val manager = context.getSystemService(NotificationManager::class.java)
        manager.createNotificationChannel(
            NotificationChannel(ALERT_CHANNEL, context.getString(R.string.channel_protection_alerts), NotificationManager.IMPORTANCE_HIGH),
        )
        val notice = Notification.Builder(context, ALERT_CHANNEL)
            .setSmallIcon(R.drawable.ic_notification)
            .setContentTitle(context.getString(R.string.notice_off_title))
            .setContentText(context.getString(R.string.notice_off_text))
            .setContentIntent(MainActivity.open(context))
            .setAutoCancel(true)
            .build()
        runCatching { manager.notify(STOPPED_ID, notice) }
    }

    fun clearStopped(context: Context) {
        runCatching { context.getSystemService(NotificationManager::class.java).cancel(STOPPED_ID) }
    }
}
