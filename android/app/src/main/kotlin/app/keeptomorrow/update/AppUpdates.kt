package app.keeptomorrow.update

import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.pm.PackageInstaller
import android.os.Build
import android.util.Log
import app.keeptomorrow.BuildConfig
import app.keeptomorrow.lock.Policies
import java.io.File

private const val TAG = "AppUpdates"

/**
 * New app versions while locked. A locked phone can't install apps (see Policies), so the app
 * installs its own updates: as device owner, it may do that without asking the user. The server
 * publishes a small manifest with the newest version's size and SHA-256 (scripts/publish-app.sh).
 * The manifest isn't signed: Android only installs an update signed with the same key as the
 * installed app, and that's what proves an update is ours.
 */
object AppUpdates {
    private const val BASE = BuildConfig.SERVER_URL + "/app/v1"
    private const val HEADER = "keeptomorrow-app 1"
    private const val MAX_SIZE = 64L shl 20
    private val FILE = Regex("""KeepTomorrow-[0-9]+\.apk""")
    private val SHA256 = Regex("""[0-9a-f]{64}""")

    class Manifest(val versionCode: Long, val versionName: String, val file: String, val size: Long, val sha256: String)

    /** Installs a newer version if there is one. Call off the main thread, and interrupt that thread to stop. */
    @Synchronized // The daily and the overdue job share the download.
    fun update(context: Context) {
        check(Policies.isOwner(context)) { "Not device owner" } // Else Android would ask the user.
        val manifest = checkNotNull(parse(Download.bytes("$BASE/manifest", 4096).decodeToString())) { "Bad manifest" }
        if (!isNewer(manifest, BuildConfig.VERSION_CODE.toLong())) return
        val apk = File(context.cacheDir, "update.apk")
        try {
            Download.file("$BASE/${manifest.file}", manifest.size, manifest.sha256, apk)
            Log.i(TAG, "Installing ${manifest.versionName}")
            install(context, apk)
        } finally {
            apk.delete() // The install session has its own copy.
        }
    }

    /** Only ever up. Android refuses an older version too, unless asked to allow it. */
    internal fun isNewer(manifest: Manifest, installed: Long) = manifest.versionCode > installed

    /** Reads the header, then one `<key> <value>` line per field. Null if a field is missing or off. */
    internal fun parse(text: String): Manifest? {
        val lines = text.lines().filter { it.isNotBlank() }
        if (lines.firstOrNull() != HEADER) return null
        val fields = lines.drop(1).associate { it.substringBefore(' ') to it.substringAfter(' ', "") }
        return Manifest(
            versionCode = fields["versionCode"]?.toLongOrNull()?.takeIf { it > 0 } ?: return null,
            versionName = fields["versionName"]?.takeIf { it.isNotBlank() } ?: return null,
            file = fields["file"]?.takeIf { FILE.matches(it) } ?: return null,
            size = fields["size"]?.toLongOrNull()?.takeIf { it in 1..MAX_SIZE } ?: return null,
            sha256 = fields["sha256"]?.takeIf { SHA256.matches(it) } ?: return null,
        )
    }

    private fun install(context: Context, apk: File) {
        val installer = context.packageManager.packageInstaller
        val params = PackageInstaller.SessionParams(PackageInstaller.SessionParams.MODE_FULL_INSTALL).apply {
            setAppPackageName(context.packageName) // Only ever our own app.
            setSize(apk.length())
            if (Build.VERSION.SDK_INT >= 31) setRequireUserAction(PackageInstaller.SessionParams.USER_ACTION_NOT_REQUIRED)
        }
        installer.openSession(installer.createSession(params)).use { session ->
            try {
                session.openWrite("app.apk", 0, apk.length()).use { out ->
                    apk.inputStream().use { it.copyTo(out) }
                    session.fsync(out)
                }
                // Android adds the result to this intent, so it must be mutable.
                val flags = if (Build.VERSION.SDK_INT >= 31) PendingIntent.FLAG_MUTABLE else 0
                val result = PendingIntent.getBroadcast(context, 0, Intent(context, InstallResult::class.java), flags)
                // Android ends our process to replace the app. The new version restarts the filter (BootReceiver).
                session.commit(result.intentSender)
            } catch (e: Exception) {
                session.abandon()
                throw e
            }
        }
    }
}

/** Logs why Android didn't install an update, e.g. one signed with another key. */
class InstallResult : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        val status = intent.getIntExtra(PackageInstaller.EXTRA_STATUS, PackageInstaller.STATUS_FAILURE)
        if (status != PackageInstaller.STATUS_SUCCESS) {
            Log.w(TAG, "Not installed: ${intent.getStringExtra(PackageInstaller.EXTRA_STATUS_MESSAGE)}")
        }
    }
}

/** Looks for a new app version once a day (see [DailyJob]). */
class AppUpdateJob : DailyJob(ID, NAME) {
    override fun work(context: Context) = AppUpdates.update(context)

    companion object {
        private const val ID = 5 // And 6 when overdue.
        private const val NAME = "app_updates"

        fun schedule(context: Context) = DailyJob.schedule(context, AppUpdateJob::class.java, ID, NAME)
        fun cancel(context: Context) = DailyJob.cancel(context, ID)
    }
}
