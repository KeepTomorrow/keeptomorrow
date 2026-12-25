package app.keeptomorrow.ui

import android.content.Context
import android.widget.Toast
import androidx.activity.compose.BackHandler
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.toggleable
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.Checkbox
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedCard
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.RadioButton
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.unit.dp
import app.keeptomorrow.R
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/** A full screen: a title, scrolling content, and the buttons at the bottom. */
@Composable
fun Page(
    title: String,
    onBack: (() -> Unit)? = null,
    buttons: @Composable ColumnScope.() -> Unit = {},
    content: @Composable ColumnScope.() -> Unit,
) {
    if (onBack != null) BackHandler(onBack = onBack)
    Scaffold(
        bottomBar = {
            Column(
                Modifier.fillMaxWidth().navigationBarsPadding().imePadding().padding(24.dp),
                verticalArrangement = Arrangement.spacedBy(8.dp),
                content = buttons,
            )
        },
    ) { padding ->
        Column(
            Modifier.padding(padding).fillMaxSize().verticalScroll(rememberScrollState())
                .padding(horizontal = 24.dp, vertical = 32.dp),
            verticalArrangement = Arrangement.spacedBy(16.dp),
        ) {
            Row(
                Modifier.fillMaxWidth(),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(12.dp),
            ) {
                Text(title, style = MaterialTheme.typography.headlineMedium, modifier = Modifier.weight(1f))
                LanguageButton()
            }
            content()
        }
    }
}

@Composable
fun Paragraph(text: String) = Text(text, style = MaterialTheme.typography.bodyLarge)

@Composable
fun Heading(text: String) = Text(text, style = MaterialTheme.typography.titleMedium)

/** Numbered instructions. */
@Composable
fun Steps(vararg steps: String) = Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
    steps.forEachIndexed { i, step -> Paragraph("${i + 1}. $step") }
}

@Composable
fun Bullets(items: List<String>) = Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
    for (item in items) Paragraph("•  $item")
}

@Composable
fun MainButton(text: String, enabled: Boolean = true, onClick: () -> Unit) =
    Button(onClick, Modifier.fillMaxWidth(), enabled) { Text(text) }

@Composable
fun OtherButton(text: String, enabled: Boolean = true, onClick: () -> Unit) =
    OutlinedButton(onClick, Modifier.fillMaxWidth(), enabled) { Text(text) }

/** One of several options, as a card with a radio button. */
@Composable
fun Choice(title: String, text: String, selected: Boolean, onClick: () -> Unit) = OutlinedCard(
    Modifier.fillMaxWidth().selectable(selected, role = Role.RadioButton, onClick = onClick),
) {
    Row(Modifier.padding(16.dp), verticalAlignment = Alignment.Top) {
        RadioButton(selected, onClick = null)
        Column(Modifier.padding(start = 12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            Heading(title)
            Text(text, style = MaterialTheme.typography.bodyMedium)
        }
    }
}

/** A labelled on/off switch. */
@Composable
fun Toggle(title: String, text: String, on: Boolean, onChange: (Boolean) -> Unit) = Row(
    Modifier.fillMaxWidth().toggleable(on, role = Role.Switch, onValueChange = onChange),
    verticalAlignment = Alignment.CenterVertically,
) {
    Column(Modifier.weight(1f).padding(end = 16.dp)) {
        Heading(title)
        Text(text, style = MaterialTheme.typography.bodyMedium)
    }
    Switch(on, onCheckedChange = null)
}

/** A checkbox with what the user agrees to. */
@Composable
fun Agree(text: String, agreed: Boolean, onChange: (Boolean) -> Unit) = Row(
    Modifier.fillMaxWidth().toggleable(agreed, role = Role.Checkbox, onValueChange = onChange),
    verticalAlignment = Alignment.CenterVertically,
) {
    Checkbox(agreed, onCheckedChange = null)
    Text(text, Modifier.padding(start = 12.dp), style = MaterialTheme.typography.bodyLarge)
}

@Composable
fun PinField(value: String, label: String, onChange: (String) -> Unit) = OutlinedTextField(
    value,
    onValueChange = { typed -> onChange(typed.filter(Char::isDigit)) },
    modifier = Modifier.fillMaxWidth(),
    label = { Text(label) },
    singleLine = true,
    visualTransformation = PasswordVisualTransformation(),
    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.NumberPassword),
)

/** Runs blocking work (lock changes, file access) off the main thread. */
suspend fun <T> io(work: () -> T): T = withContext(Dispatchers.IO) { work() }

fun Context.toast(message: String) = Toast.makeText(this, message, Toast.LENGTH_LONG).show()

/** Localized duration for "in X" phrases: e.g. "6 days, 23 hours", "40 minutes", "30 seconds". */
fun duration(context: Context, ms: Long): String {
    val res = context.resources
    val seconds = ((ms + 999) / 1000).coerceAtLeast(1).toInt()
    if (seconds < 60) return res.getQuantityString(R.plurals.duration_seconds, seconds, seconds)
    val minutes = (seconds + 59) / 60
    val days = minutes / (24 * 60)
    val hours = minutes / 60 % 24
    val mins = minutes % 60
    return when {
        days > 0 -> {
            val d = res.getQuantityString(R.plurals.duration_days, days, days)
            if (hours > 0) context.getString(R.string.duration_join, d, res.getQuantityString(R.plurals.duration_hours, hours, hours)) else d
        }
        hours > 0 -> {
            val h = res.getQuantityString(R.plurals.duration_hours, hours, hours)
            if (mins > 0) context.getString(R.string.duration_join, h, res.getQuantityString(R.plurals.duration_minutes, mins, mins)) else h
        }
        else -> res.getQuantityString(R.plurals.duration_minutes, minutes, minutes)
    }
}

/** Pure-JVM English duration helper retained for unit tests. */
fun duration(ms: Long): String {
    val seconds = (ms + 999) / 1000
    if (seconds < 60) return count(seconds, "second")
    val minutes = (seconds + 59) / 60
    val days = minutes / (24 * 60)
    val hours = minutes / 60 % 24
    return when {
        days > 0 -> count(days, "day") + if (hours > 0) ", " + count(hours, "hour") else ""
        hours > 0 -> count(hours, "hour") + if (minutes % 60 > 0) ", " + count(minutes % 60, "minute") else ""
        else -> count(minutes, "minute")
    }
}

private fun count(n: Long, unit: String) = if (n == 1L) "1 $unit" else "$n ${unit}s"
