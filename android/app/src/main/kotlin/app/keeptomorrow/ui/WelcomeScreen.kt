package app.keeptomorrow.ui

import android.content.Context
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import app.keeptomorrow.R
import app.keeptomorrow.filter.Category
import app.keeptomorrow.lock.RestrictionLevel

/** Remembers that the user read the welcome screen and whether they chose Strict setup. */
object Welcome {
    private const val PREFS = "app"
    private const val KEY = "welcome_done"
    private const val LEVEL = "chosen_level"

    fun isDone(context: Context) = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).getBoolean(KEY, false)

    fun done(context: Context) = set(context, true)

    fun reset(context: Context) {
        context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit()
            .putBoolean(KEY, false)
            .remove(LEVEL)
            .apply()
    }

    fun chosenLevel(context: Context): RestrictionLevel? =
        context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).getString(LEVEL, null)
            ?.let { runCatching { RestrictionLevel.valueOf(it) }.getOrNull() }

    fun chooseLevel(context: Context, level: RestrictionLevel?) {
        context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit().apply {
            if (level == null) remove(LEVEL) else putString(LEVEL, level.name)
        }.apply()
    }

    private fun set(context: Context, done: Boolean) =
        context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit().putBoolean(KEY, done).apply()
}

@Composable
fun WelcomeScreen(onAgree: () -> Unit) {
    val context = LocalContext.current
    var agreed by remember { mutableStateOf(false) }
    Page(
        "KeepTomorrow",
        buttons = {
            Agree(stringResource(R.string.welcome_agree), agreed) { agreed = it }
            MainButton(stringResource(R.string.action_continue), enabled = agreed, onClick = onAgree)
        },
    ) {
        Paragraph(stringResource(R.string.welcome_intro))
        Heading(stringResource(R.string.welcome_blocks_heading))
        Paragraph(whatItBlocks(context, Category.available(context)))
        Heading(stringResource(R.string.welcome_levels_heading))
        Paragraph(stringResource(R.string.welcome_levels_body))
        Paragraph(stringResource(R.string.welcome_levels_free))
        Heading(stringResource(R.string.welcome_private_heading))
        Paragraph(stringResource(R.string.welcome_private_body))
    }
}

/** Localized welcome copy: gambling, plus the optional categories this build has. */
internal fun whatItBlocks(context: Context, categories: List<Category>): String {
    val base = context.getString(R.string.welcome_blocks_gambling)
    if (categories.isEmpty()) return base
    val extras = categories.map { it.phrase(context) }
    val joined = when (extras.size) {
        1 -> extras[0]
        2 -> context.getString(R.string.list_pair, extras[0], extras[1])
        else -> context.getString(R.string.list_last, extras.dropLast(1).joinToString(", "), extras.last())
    }
    return context.getString(R.string.welcome_blocks_extras, base, joined)
}

/** Pure-JVM English helper retained for unit tests. */
internal fun whatItBlocks(categories: List<Category>): String {
    val extras = categories.map { it.phrase }
    val list = if (extras.size < 3) extras.joinToString(" and ") else extras.dropLast(1).joinToString(", ") + ", and " + extras.last()
    return "Casinos, betting, lotteries, and case-opening and skin-gambling sites." +
        if (extras.isEmpty()) "" else " If you like, also $list."
}
