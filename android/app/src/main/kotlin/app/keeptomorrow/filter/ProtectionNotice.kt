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
    private const val CHANNEL = "protection"

    fun build(context: Context): Notification {
        context.getSystemService(NotificationManager::class.java).createNotificationChannel(
            NotificationChannel(CHANNEL, "Protection", NotificationManager.IMPORTANCE_LOW),
        )
        return Notification.Builder(context, CHANNEL)
            .setSmallIcon(R.drawable.ic_notification)
            .setContentTitle("KeepTomorrow is on")
            .setContentText("Gambling sites are blocked on this phone.")
            .setContentIntent(MainActivity.open(context))
            .setOngoing(true)
            .build()
    }
}
