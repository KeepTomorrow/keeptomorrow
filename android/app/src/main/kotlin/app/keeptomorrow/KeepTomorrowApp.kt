package app.keeptomorrow

import android.app.Application
import app.keeptomorrow.lock.ReapplyJob

/** Android doesn't restart a VPN whose app crashed, so a crash asks for the filter to come back soon. */
class KeepTomorrowApp : Application() {
    override fun onCreate() {
        super.onCreate()
        val crash = Thread.getDefaultUncaughtExceptionHandler()
        Thread.setDefaultUncaughtExceptionHandler { thread, error ->
            runCatching { ReapplyJob.soon(this) }
            crash?.uncaughtException(thread, error)
        }
    }
}
