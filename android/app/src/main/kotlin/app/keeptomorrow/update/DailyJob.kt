package app.keeptomorrow.update

import android.app.job.JobInfo
import android.app.job.JobParameters
import android.app.job.JobScheduler
import android.app.job.JobService
import android.content.ComponentName
import android.content.Context
import android.util.Log
import java.util.concurrent.ConcurrentHashMap
import kotlin.concurrent.thread

/**
 * Runs [work] once a day, on Wi-Fi or another network that isn't metered. Once a week passes
 * without a successful run, it also tries on any network, so mobile data or a Wi-Fi marked as
 * metered can't hold it back. Job [id] is the daily run and [id] + 1 the overdue one. The prefs
 * file [name] keeps the time of the last successful run.
 */
abstract class DailyJob(private val id: Int, private val name: String) : JobService() {
    private val workers = ConcurrentHashMap<Int, Thread>()

    /** Runs on its own thread. Stop when the thread is interrupted. */
    protected abstract fun work(context: Context)

    override fun onStartJob(params: JobParameters): Boolean {
        val worker = thread(start = false) {
            val result = runCatching { work(applicationContext) }
                .onFailure { Log.i(javaClass.simpleName, "Not done: ${it.message}") }
            if (result.isSuccess) prefs(applicationContext, name).edit().putLong(CHECKED, System.currentTimeMillis()).apply()
            workers.remove(params.jobId, Thread.currentThread())
            jobFinished(params, result.isFailure && params.jobId == id + 1) // The daily run tries again tomorrow.
        }
        workers[params.jobId] = worker
        worker.start()
        return true
    }

    // Android may start the job again right away, so this run must stop.
    override fun onStopJob(params: JobParameters): Boolean {
        workers.remove(params.jobId)?.interrupt()
        return true
    }

    companion object {
        private const val CHECKED = "checked_at"
        private const val DAY = 24 * 60 * 60 * 1000L

        fun schedule(context: Context, job: Class<out DailyJob>, id: Int, name: String) {
            val scheduler = context.getSystemService(JobScheduler::class.java)
            if (scheduler.getPendingJob(id) == null) {
                scheduler.schedule(
                    JobInfo.Builder(id, ComponentName(context, job))
                        .setPeriodic(DAY)
                        .setRequiredNetworkType(JobInfo.NETWORK_TYPE_UNMETERED)
                        .setPersisted(true)
                        .build()
                )
            }
            val prefs = prefs(context, name)
            val now = System.currentTimeMillis()
            if (!prefs.contains(CHECKED)) prefs.edit().putLong(CHECKED, now).apply() // Counts from locking.
            if (overdue(prefs.getLong(CHECKED, now), now) && scheduler.getPendingJob(id + 1) == null) {
                scheduler.schedule(
                    JobInfo.Builder(id + 1, ComponentName(context, job))
                        .setRequiredNetworkType(JobInfo.NETWORK_TYPE_ANY)
                        .setBackoffCriteria(60 * 60 * 1000L, JobInfo.BACKOFF_POLICY_EXPONENTIAL)
                        .setPersisted(true)
                        .build()
                )
            }
        }

        fun cancel(context: Context, id: Int) {
            val scheduler = context.getSystemService(JobScheduler::class.java)
            scheduler.cancel(id)
            scheduler.cancel(id + 1)
        }

        /** True once a week passed since the last successful run, or if the clock went back. */
        internal fun overdue(checked: Long, now: Long) = now - checked !in 0..7 * DAY

        private fun prefs(context: Context, name: String) = context.getSharedPreferences(name, Context.MODE_PRIVATE)
    }
}
