package app.keeptomorrow.alerts

import android.app.job.JobInfo
import android.app.job.JobParameters
import android.app.job.JobScheduler
import android.app.job.JobService
import android.content.ComponentName
import android.content.Context
import android.util.Log
import kotlin.concurrent.thread

/**
 * Brings the server up to date ([Alerts.sync]): daily while someone gets the emails (job 7), and soon
 * after each change, trying again until it gets through (job 8).
 */
class AlertJob : JobService() {
    override fun onStartJob(params: JobParameters): Boolean {
        thread {
            val failed = runCatching { Alerts.sync(applicationContext) }
                .onFailure { Log.i(TAG, "Not done: ${it.message}") }
                .isFailure
            // Two days without a check-in email the trusted person, so don't wait for tomorrow.
            if (failed && params.jobId == DAILY) soon(applicationContext)
            jobFinished(params, failed && params.jobId == SOON)
        }
        return true
    }

    override fun onStopJob(params: JobParameters) = true

    companion object {
        private const val TAG = "AlertJob"
        private const val DAILY = 7
        private const val SOON = 8
        private const val HOUR = 60 * 60 * 1000L

        /** Checks in daily while someone gets the emails. */
        fun schedule(context: Context) {
            val scheduler = context.getSystemService(JobScheduler::class.java)
            if (Alerts.contact(context) == null) return scheduler.cancel(DAILY)
            if (scheduler.getPendingJob(DAILY) != null) return
            scheduler.schedule(
                JobInfo.Builder(DAILY, ComponentName(context, AlertJob::class.java))
                    .setPeriodic(24 * HOUR, 4 * HOUR) // Late in each day, so check-ins stay about a day apart.
                    .setRequiredNetworkType(JobInfo.NETWORK_TYPE_ANY)
                    .setPersisted(true)
                    .build()
            )
        }

        /** Sends what changed once there's a network, with growing pauses between tries. */
        fun soon(context: Context) {
            context.getSystemService(JobScheduler::class.java).schedule(
                JobInfo.Builder(SOON, ComponentName(context, AlertJob::class.java))
                    .setRequiredNetworkType(JobInfo.NETWORK_TYPE_ANY)
                    .setBackoffCriteria(30_000, JobInfo.BACKOFF_POLICY_EXPONENTIAL)
                    .setPersisted(true)
                    .build()
            )
        }
    }
}
