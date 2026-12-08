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
        // A file the download lacks, such as a newer category, comes from the app.
        val open: (String) -> InputStream = { path ->
            folder?.let { File(it, path) }?.takeIf { it.isFile }?.inputStream() ?: context.assets.open(path)
        }
        val alwaysOn = (folder?.let { File(it, ALWAYS_ON).list() } ?: context.assets.list(ALWAYS_ON)).orEmpty()
        val categories = if (includeUserData) Category.enabled(context).map { it.asset } else emptyList()
        val files = alwaysOn.filter { it.endsWith(".txt") || it.endsWith(".hashes") }.map { "$ALWAYS_ON/$it" } + categories
        val builder = Blocklist.Builder()
        for (file in files) runCatching { builder.addFile(file, open(file)) }
        builder.build()
    }
}
