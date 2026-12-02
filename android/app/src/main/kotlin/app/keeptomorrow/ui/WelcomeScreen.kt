package app.keeptomorrow.ui

import android.content.Context
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue

/** Remembers that the user read the welcome screen and agreed. */
object Welcome {
    private const val PREFS = "app"
    private const val KEY = "welcome_done"

    fun isDone(context: Context) = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).getBoolean(KEY, false)

    fun done(context: Context) = set(context, true)

    fun reset(context: Context) = set(context, false)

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
        Paragraph("A self-exclusion tool for gambling. It blocks gambling sites on this phone, in every browser and app.")
        Heading("What it blocks")
        Paragraph("Casinos, betting, lotteries, and case-opening and skin-gambling sites. If you like, also crypto trading, stock and forex trading, and skin markets.")
        Heading("Hard to undo, on purpose")
        Paragraph("Once locked, KeepTomorrow can't be uninstalled or switched off on a bad day. Safe mode, factory reset and other ways around it are blocked too.")
        Paragraph("To unlock, you need your trusted person's PIN, or you ask and wait 7 days.")
        Heading("Private")
        Paragraph("The filter runs on this phone. What you look up is never sent to us.")
        Agree("This is my own phone, and I understand the lock is hard to undo.", agreed) { agreed = it }
    }
}
