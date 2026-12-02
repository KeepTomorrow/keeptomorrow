package app.keeptomorrow.filter

import android.content.Context

/** Optional extra blocklists. Gambling itself is always on and isn't a category. */
enum class Category(val title: String, val description: String) {
    CRYPTO("Crypto trading", "Exchanges, trading apps and memecoin sites."),
    TRADING("Stock, CFD and forex trading", "Brokers, CFD and forex platforms, prop-trading challenges."),
    SKINS("Skin trading markets", "Marketplaces for game skins. Steam itself stays allowed.");

    val asset: String get() = "categories/${name.lowercase()}.hashes"

    companion object {
        private const val PREFS = "categories"

        fun enabled(context: Context): Set<Category> {
            val prefs = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
            return entries.filter { prefs.getBoolean(it.name, false) }.toSet()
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
