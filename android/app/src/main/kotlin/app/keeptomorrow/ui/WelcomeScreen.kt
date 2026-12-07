package app.keeptomorrow.ui

import android.content.Context
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.platform.LocalContext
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
    var agreed by remember { mutableStateOf(false) }
    Page(
        "KeepTomorrow",
        buttons = { MainButton("Continue", enabled = agreed, onClick = onAgree) },
    ) {
        Paragraph("A free self-exclusion tool for gambling. It blocks gambling sites on this phone, in every browser and app.")
        Heading("What it blocks")
        Paragraph(whatItBlocks(Category.available(LocalContext.current)))
        Heading("Choose your level of restriction")
        Paragraph("Pick Light for a simple filter, Standard for a PIN or 7-day wait without removing accounts, or Strict for a full device-owner lock.")
        Paragraph("Every level is free. You can upgrade to a stricter level anytime; downgrading requires your unlock.")
        Heading("Private")
        Paragraph("The filter runs on this phone. What you look up is never sent to us.")
        Agree("This is my own phone, and I understand how KeepTomorrow works.", agreed) { agreed = it }
    }
}

/** What the welcome screen says is blocked: gambling, and the optional categories this build has. */
internal fun whatItBlocks(categories: List<Category>): String {
    val extras = categories.map { it.phrase }
    val list = if (extras.size < 3) extras.joinToString(" and ") else extras.dropLast(1).joinToString(", ") + ", and " + extras.last()
    return "Casinos, betting, lotteries, and case-opening and skin-gambling sites." +
        if (extras.isEmpty()) "" else " If you like, also $list."
}
