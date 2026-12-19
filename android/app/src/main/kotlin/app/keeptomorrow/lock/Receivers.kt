package app.keeptomorrow.lock

import android.app.admin.DeviceAdminReceiver
import android.app.job.JobInfo
import android.app.job.JobParameters
import android.app.job.JobScheduler
import android.app.job.JobService
import android.content.BroadcastReceiver
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import app.keeptomorrow.alerts.OffTime
import kotlin.concurrent.thread

/** Device-owner entry point, set once with `adb shell dpm set-device-owner`. */
class AdminReceiver : DeviceAdminReceiver()

/** Re-applies the rules after every boot and app update, and when an app is installed ([BypassApps]). */
class BootReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        val app = context.applicationContext
        val pending = goAsync()
        thread {
            try {
                if (intent.action == Intent.ACTION_BOOT_COMPLETED) OffTime.booted(app)
                Lock.reapply(app)
            } finally {
                pending.finish()
            }
        }
    }
}

/**
 * Runs every ~15 minutes, and once soon after a crash: re-applies the rules, restarts the filter
 * and closes an expired maintenance window.
 */
class ReapplyJob : JobService() {
    override fun onStartJob(params: JobParameters): Boolean {
        thread {
            try {
                Lock.reapply(applicationContext)
            } finally {
                jobFinished(params, false)
            }
        }
        return true
    }

    override fun onStopJob(params: JobParameters) = true

    companion object {
        private const val ID = 1
        private const val SOON_ID = 2

        fun schedule(context: Context) {
            val scheduler = context.getSystemService(JobScheduler::class.java)
            if (scheduler.getPendingJob(ID) != null) return
            scheduler.schedule(
                JobInfo.Builder(ID, ComponentName(context, ReapplyJob::class.java))
                    .setPeriodic(15 * 60 * 1000L)
                    .setPersisted(true)
                    .build()
            )
        }

        /** Runs the job once within seconds, e.g. while the app crashes. */
        fun soon(context: Context) {
            context.getSystemService(JobScheduler::class.java).schedule(
                JobInfo.Builder(SOON_ID, ComponentName(context, ReapplyJob::class.java))
                    .setMinimumLatency(2_000)
                    .setOverrideDeadline(10_000)
                    .build()
            )
        }

        fun cancel(context: Context) = context.getSystemService(JobScheduler::class.java).cancel(ID)
    }
}
