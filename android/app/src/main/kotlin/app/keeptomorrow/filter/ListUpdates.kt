package app.keeptomorrow.filter

import android.content.Context
import app.keeptomorrow.BuildConfig
import app.keeptomorrow.update.DailyJob
import app.keeptomorrow.update.Download
import org.bouncycastle.math.ec.rfc8032.Ed25519
import java.io.File

/**
 * Newer blocklists without an app update. The server publishes a manifest with the SHA-256 of
 * every list file, signed with our list key (scripts/publish-lists.sh). The app checks the
 * signature and every file before it swaps the new set in. The lists inside the app stay the
 * fallback, and whichever set is newer is used.
 */
object ListUpdates {
    private const val BASE = BuildConfig.SERVER_URL + "/lists/v1"
    private const val HEADER = "keeptomorrow-lists 1"
    private const val MAX_FILE = 64L shl 20

    /** The public half of the list signing key. The private half never leaves our computers. */
    private val PUBLIC_KEY = hex("2656e96cd0c784db0fca372f0974897db17fda21cc07de0b15626b339690bcf2")
    private val PATH = Regex("""(blocklist|categories)/[a-z0-9-]+\.(txt|hashes)""")
    private val SHA256 = Regex("""[0-9a-f]{64}""")
    private val updating = Any()

    class Entry(val sha256: String, val size: Long, val path: String)
    class Manifest(val version: Long, val entries: List<Entry>)

    /** The folder with the last complete download, or null if there's none or the lists inside the app are newer. */
    fun folder(context: Context): File? {
        val dir = File(context.filesDir, "lists")
        val installed = installed(dir) ?: return null
        return dir.takeIf { installed.version > bundledVersion(context) }
    }

    /**
     * Fetches and installs newer lists. Call off the main thread, and interrupt that thread to stop.
     * Returns true if the lists changed.
     */
    fun update(context: Context): Boolean = synchronized(updating) { // One at a time: they share lists.new.
        val text = Download.bytes("$BASE/manifest", 1L shl 16)
        check(verify(text, Download.bytes("$BASE/manifest.sig", 64))) { "Bad signature" }
        val manifest = checkNotNull(parse(text.decodeToString())) { "Bad manifest" }
        val current = folder(context)
        val installed = current?.let(::installed)
        if (manifest.version <= (installed?.version ?: bundledVersion(context))) return false

        val unchanged = installed?.entries.orEmpty().map { it.sha256 to it.path }.toSet()
        val next = File(context.filesDir, "lists.new").apply { deleteRecursively() }
        for (entry in manifest.entries) {
            val target = File(next, entry.path).apply { parentFile!!.mkdirs() }
            // Unchanged files are copied from the current set, or downloaded if the copy doesn't match.
            val copied = entry.sha256 to entry.path in unchanged && runCatching {
                File(current, entry.path).inputStream().use { Download.save(it, entry.size, entry.sha256, target) }
            }.isSuccess
            if (!copied) Download.file("$BASE/${entry.sha256}", entry.size, entry.sha256, target)
        }
        File(next, "manifest").writeBytes(text) // Written last: a folder without it is never used.
        synchronized(this) { // Not while ListLoader reads.
            val dir = File(context.filesDir, "lists")
            dir.deleteRecursively() // If this is cut short, installed() rejects what's left.
            check(next.renameTo(dir)) { "Couldn't install the lists" }
        }
        true
    }

    internal fun verify(message: ByteArray, signature: ByteArray, key: ByteArray = PUBLIC_KEY): Boolean =
        signature.size == Ed25519.SIGNATURE_SIZE && Ed25519.verify(signature, 0, key, 0, message, 0, message.size)

    /** Reads a manifest: a header, `version <n>`, then `<sha256> <size> <path>` per file. Null if anything is off. */
    internal fun parse(text: String): Manifest? {
        val lines = text.lines().filter { it.isNotBlank() }
        if (lines.size < 3 || lines[0] != HEADER) return null
        val version = lines[1].removePrefix("version ").toLongOrNull() ?: return null
        val entries = lines.drop(2).map { line ->
            val parts = line.split(' ')
            val size = parts.getOrNull(1)?.toLongOrNull()
            if (parts.size != 3 || !SHA256.matches(parts[0]) || size == null || size !in 1..MAX_FILE || !PATH.matches(parts[2])) {
                return null
            }
            Entry(parts[0], size, parts[2])
        }
        return Manifest(version, entries).takeIf { entries.distinctBy { it.path }.size == entries.size }
    }

    /** The manifest of the set in [dir], or null if the set is missing, broken or incomplete. */
    internal fun installed(dir: File): Manifest? =
        runCatching { parse(File(dir, "manifest").readText()) }.getOrNull()
            ?.takeIf { manifest -> manifest.entries.all { File(dir, it.path).length() == it.size } }

    /** The version of the lists inside the app, written by scripts/update-lists.sh. */
    private fun bundledVersion(context: Context): Long =
        runCatching { context.assets.open("lists.version").use { it.readBytes().decodeToString().trim().toLong() } }
            .getOrDefault(0)

    private fun hex(text: String) = ByteArray(text.length / 2) { text.substring(it * 2, it * 2 + 2).toInt(16).toByte() }
}

/** Looks for newer lists once a day (see [DailyJob]), and reloads the filter when they changed. */
class ListUpdateJob : DailyJob(ID, NAME) {
    override fun work(context: Context) {
        if (!ListUpdates.update(context)) return
        GamblingApps.reload() // Strict pauses newly listed apps at the next reapply, within 15 minutes.
        runCatching { FilterVpnService.send(context, FilterVpnService.ACTION_RELOAD) }
    }

    companion object {
        private const val ID = 3 // And 4 when overdue.
        private const val NAME = "lists"

        fun schedule(context: Context) = DailyJob.schedule(context, ListUpdateJob::class.java, ID, NAME)
        fun cancel(context: Context) = DailyJob.cancel(context, ID)
    }
}
