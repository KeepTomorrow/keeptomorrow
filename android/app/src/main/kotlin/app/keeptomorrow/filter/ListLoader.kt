package app.keeptomorrow.filter

import android.content.Context
import java.io.File
import java.io.InputStream

/** Loads the always-on lists plus the categories the user switched on, from the newest verified set. */
object ListLoader {
    private const val ALWAYS_ON = "blocklist"

    fun load(context: Context, includeUserData: Boolean = true): Blocklist = synchronized(ListUpdates) { // Not while an update swaps the files.
        // Before first unlock (Direct Boot), credential-encrypted files and preferences aren't readable yet,
        // so fall back to the bundled gambling lists until the phone unlocks and reloads.
        val folder = if (includeUserData) ListUpdates.folder(context) else null
        val alwaysOn = (folder?.let { File(it, ALWAYS_ON).list() } ?: context.assets.list(ALWAYS_ON)).orEmpty()
        val categories = if (includeUserData) Category.enabled(context).map { it.asset } else emptyList()
        val files = alwaysOn.filter { it.endsWith(".txt") || it.endsWith(".hashes") }.map { "$ALWAYS_ON/$it" } + categories
        val builder = Blocklist.Builder()
        for (file in files) runCatching { builder.addFile(file, open(context, file, folder)) }
        if (includeUserData) builder.add(CustomDomains.all(context).asSequence())
        builder.build()
    }

    /** One list file from the newest verified set. */
    fun open(context: Context, path: String): InputStream = synchronized(ListUpdates) {
        open(context, path, ListUpdates.folder(context))
    }

    // A file the download lacks, such as a newer category, comes from the app.
    private fun open(context: Context, path: String, folder: File?): InputStream =
        folder?.let { File(it, path) }?.takeIf { it.isFile }?.inputStream() ?: context.assets.open(path)
}
