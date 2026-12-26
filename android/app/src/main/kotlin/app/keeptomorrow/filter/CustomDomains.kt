package app.keeptomorrow.filter

import android.content.Context

/**
 * User-added custom blocked domains stored only on this phone (never sent anywhere).
 * Adding a domain is always allowed; removing or clearing requires an unlock at Standard and Strict.
 */
object CustomDomains {
    const val MAX_COUNT = 500
    private const val PREFS = "custom_domains"
    private const val KEY = "domains"
    private const val OWN_DOMAIN = "keeptomorrow.app"

    enum class AddResult { ADDED, ALREADY_PRESENT, INVALID, LIMIT_REACHED }

    /** Extracts a normalized lowercase domain, rejecting invalid input and KeepTomorrow's own domain. */
    fun parse(input: String): String? {
        val domain = Reports.domainFrom(input) ?: return null
        return if (isProtected(domain)) null else domain
    }

    internal fun isProtected(domain: String): Boolean =
        domain == OWN_DOMAIN || domain.endsWith(".$OWN_DOMAIN")

    internal fun canRemove(approved: Boolean): Boolean = approved

    fun all(context: Context): List<String> {
        val raw = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).getStringSet(KEY, emptySet()).orEmpty()
        return raw.mapNotNull { parse(it) }.distinct().sorted()
    }

    fun add(context: Context, input: String): Pair<AddResult, String?> {
        val domain = parse(input) ?: return AddResult.INVALID to null
        val prefs = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
        val current = prefs.getStringSet(KEY, emptySet()).orEmpty().mapNotNull { parse(it) }.toMutableSet()
        if (domain in current) return AddResult.ALREADY_PRESENT to domain
        if (current.size >= MAX_COUNT) return AddResult.LIMIT_REACHED to domain
        current.add(domain)
        prefs.edit().putStringSet(KEY, current).apply()
        return AddResult.ADDED to domain
    }

    fun remove(context: Context, domain: String, approved: Boolean): Boolean {
        if (!canRemove(approved)) return false
        val prefs = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
        val current = prefs.getStringSet(KEY, emptySet()).orEmpty().toMutableSet()
        if (!current.remove(domain)) return false
        prefs.edit().putStringSet(KEY, current).apply()
        return true
    }

    fun clear(context: Context, approved: Boolean): Boolean {
        if (!canRemove(approved)) return false
        context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit().remove(KEY).apply()
        return true
    }
}
