package app.keeptomorrow.filter

import android.content.Context
import app.keeptomorrow.BuildConfig

/**
 * Gambling apps, by exact package name. Hashed like our own domain lists and part of the signed
 * list set, so it updates daily. It sits in categories/ because older versions accept only that
 * folder and blocklist/, and they ignore a category they don't know.
 */
object GamblingApps {
    const val LIST = "categories/gambling-apps.hashes"
    private const val TEST = "org.example.listedapp" // Debug builds only: a harmless app to test with.
    @Volatile private var list: Blocklist? = null

    fun isListed(context: Context, packageName: String): Boolean =
        (BuildConfig.DEBUG && packageName == TEST) || load(context).hasExactly(packageName)

    /** Call after the lists changed. */
    fun reload() {
        list = null
    }

    private fun load(context: Context): Blocklist = list ?: Blocklist.Builder().apply {
        runCatching { addFile(LIST, ListLoader.open(context, LIST)) } // Builds from the public repo have none.
    }.build().also { list = it }
}
