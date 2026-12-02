package app.keeptomorrow.filter

import android.content.Context

/** Optional extra blocklists. Gambling itself is always on and isn't a category. [phrase] names one mid-sentence. */
enum class Category(val title: String, val phrase: String, val description: String) {
    CRYPTO("Crypto trading", "crypto trading", "Exchanges, trading apps and memecoin sites."),
    TRADING("Stock, CFD and forex trading", "stock and forex trading", "Brokers, CFD and forex platforms, prop-trading challenges."),
    SKINS("Skin trading markets", "skin markets", "Marketplaces for game skins. Steam itself stays allowed.");

    val asset: String get() = "categories/${name.lowercase()}.hashes"

    companion object {
        private const val PREFS = "categories"
        @Volatile private var inBuild: List<Category>? = null

        /**
         * The categories whose list is in this build. Builds from the public repo have none, because
         * our lists are private. Read once: the app's own assets don't change while it runs.
         */
        fun available(context: Context): List<Category> =
            inBuild ?: available(context.assets.list("categories").orEmpty()).also { inBuild = it }

        internal fun available(files: Array<out String>) = entries.filter { it.asset.substringAfterLast('/') in files }

        /** The switched-on categories. One whose list isn't in this build is ignored. */
        fun enabled(context: Context): Set<Category> {
            val prefs = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
            return available(context).filter { prefs.getBoolean(it.name, false) }.toSet()
        }

        /**
         * Switching a category on always works. Switching it off needs approval from the trusted
         * person or the waiting period, so it can't be undone on impulse. Returns false if refused.
         */
        fun set(context: Context, category: Category, on: Boolean, approved: Boolean = false): Boolean {
            val prefs = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
            if (!canChange(prefs.getBoolean(category.name, false), on, approved)) return false
            prefs.edit().putBoolean(category.name, on).apply()
            return true
        }

        internal fun canChange(isOn: Boolean, wantOn: Boolean, approved: Boolean): Boolean =
            wantOn || !isOn || approved
    }
}
