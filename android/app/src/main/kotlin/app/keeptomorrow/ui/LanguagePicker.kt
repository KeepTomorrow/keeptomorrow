package app.keeptomorrow.ui

import android.app.Activity
import android.app.LocaleManager
import android.content.Context
import android.content.res.Configuration
import android.os.Build
import android.os.LocaleList
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import app.keeptomorrow.R
import java.text.Normalizer
import java.util.Locale
import kotlin.math.PI
import kotlin.math.cos
import kotlin.math.sin

internal data class AppLanguage(
    val code: String,
    val label: String,
    val nativeName: String,
    val searchTerms: String,
)

internal object AppLocale {
    private const val PREFS = "app"
    private const val KEY = "language"

    val ALL = listOf(
        AppLanguage("en", "EN", "English", "English en uk gb us"),
        AppLanguage("de", "DE", "Deutsch", "Deutsch German de"),
        AppLanguage("da", "DA", "Dansk", "Dansk Danish da dk"),
        AppLanguage("es", "ES", "Español", "Español Spanish Espanol es"),
        AppLanguage("fr", "FR", "Français", "Français French Francais fr"),
        AppLanguage("it", "IT", "Italiano", "Italiano Italian it"),
        AppLanguage("pt", "PT", "Português", "Português Portuguese Portugues pt br"),
        AppLanguage("nl", "NL", "Nederlands", "Nederlands Dutch Holland nl"),
        AppLanguage("sv", "SV", "Svenska", "Svenska Swedish sv se"),
        AppLanguage("nb", "NB", "Norsk bokmål", "Norsk bokmål Norwegian bokmal nb no"),
        AppLanguage("fi", "FI", "Suomi", "Suomi Finnish fi"),
        AppLanguage("pl", "PL", "Polski", "Polski Polish pl"),
        AppLanguage("cs", "CS", "Čeština", "Čeština Czech Cestina cs cz"),
        AppLanguage("tr", "TR", "Türkçe", "Türkçe Turkish Turkce tr"),
        AppLanguage("ru", "RU", "Русский", "Русский Russian Russkiy ru"),
        AppLanguage("uk", "UK", "Українська", "Українська Ukrainian Ukrainska uk ua"),
    )

    private val SUPPORTED = ALL.map { it.code }.toSet()

    fun normalize(raw: String?): String {
        val base = raw?.trim()?.lowercase(Locale.ROOT)?.split('-', '_')?.firstOrNull() ?: return "en"
        val mapped = if (base == "no") "nb" else base
        return if (mapped in SUPPORTED) mapped else "en"
    }

    fun currentCode(context: Context): String {
        if (Build.VERSION.SDK_INT >= 33) {
            val locales = context.getSystemService(LocaleManager::class.java)?.applicationLocales
            if (locales != null && !locales.isEmpty) return normalize(locales[0]?.language)
        } else {
            val saved = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).getString(KEY, null)
            if (!saved.isNullOrBlank()) return normalize(saved)
        }
        return normalize(context.resources.configuration.locales[0]?.language)
    }

    fun wrap(base: Context): Context {
        if (Build.VERSION.SDK_INT >= 33) return base
        val saved = base.getSharedPreferences(PREFS, Context.MODE_PRIVATE).getString(KEY, null) ?: return base
        val code = normalize(saved)
        val locale = Locale.forLanguageTag(code)
        Locale.setDefault(locale)
        val config = Configuration(base.resources.configuration)
        config.setLocales(LocaleList(locale))
        return base.createConfigurationContext(config)
    }

    fun select(context: Context, code: String) {
        val target = normalize(code)
        context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit().putString(KEY, target).apply()
        if (Build.VERSION.SDK_INT >= 33) {
            context.getSystemService(LocaleManager::class.java)?.applicationLocales = LocaleList.forLanguageTags(target)
        } else {
            (context as? Activity)?.recreate()
        }
    }

    internal fun fold(input: String): String =
        Normalizer.normalize(input.lowercase(Locale.ROOT), Normalizer.Form.NFD)
            .replace(Regex("""[\p{Mn}]"""), "")

    internal fun filter(query: String): List<AppLanguage> {
        val q = fold(query.trim())
        if (q.isEmpty()) return ALL
        return ALL.filter { fold("${it.searchTerms} ${it.nativeName}").contains(q) }
    }
}

@Composable
fun LanguageButton() {
    val context = LocalContext.current
    val currentCode = AppLocale.currentCode(context)
    val current = AppLocale.ALL.firstOrNull { it.code == currentCode } ?: AppLocale.ALL.first()
    var open by remember { mutableStateOf(false) }

    Row(
        modifier = Modifier
            .clip(RoundedCornerShape(999.dp))
            .border(1.dp, MaterialTheme.colorScheme.outline.copy(alpha = 0.5f), RoundedCornerShape(999.dp))
            .clickable { open = true }
            .padding(horizontal = 10.dp, vertical = 6.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(6.dp),
    ) {
        FlagBadge(current.code)
        Text(current.label, style = MaterialTheme.typography.labelMedium, fontWeight = FontWeight.Bold)
    }

    if (open) {
        LanguagePickerDialog(
            currentCode = current.code,
            onDismiss = { open = false },
            onSelect = { chosen ->
                open = false
                if (chosen != current.code) AppLocale.select(context, chosen)
            },
        )
    }
}

@Composable
private fun LanguagePickerDialog(currentCode: String, onDismiss: () -> Unit, onSelect: (String) -> Unit) {
    var query by remember { mutableStateOf("") }
    val shown = remember(query) { AppLocale.filter(query) }

    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(stringResource(R.string.language_title)) },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                OutlinedTextField(
                    value = query,
                    onValueChange = { query = it },
                    placeholder = { Text(stringResource(R.string.language_search)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                if (shown.isEmpty()) {
                    Text(
                        stringResource(R.string.language_empty),
                        style = MaterialTheme.typography.bodyMedium,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                        modifier = Modifier.padding(vertical = 12.dp),
                    )
                } else {
                    LazyColumn(
                        modifier = Modifier.fillMaxWidth().heightIn(max = 320.dp),
                        verticalArrangement = Arrangement.spacedBy(2.dp),
                    ) {
                        items(shown, key = { it.code }) { lang ->
                            val selected = lang.code == currentCode
                            Row(
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .clip(RoundedCornerShape(8.dp))
                                    .background(if (selected) MaterialTheme.colorScheme.primaryContainer else Color.Transparent)
                                    .clickable { onSelect(lang.code) }
                                    .padding(horizontal = 10.dp, vertical = 10.dp),
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(10.dp),
                            ) {
                                FlagBadge(lang.code)
                                Text(
                                    lang.nativeName,
                                    modifier = Modifier.weight(1f),
                                    style = MaterialTheme.typography.bodyMedium,
                                    fontWeight = if (selected) FontWeight.Bold else FontWeight.Normal,
                                )
                                Text(
                                    lang.label,
                                    style = MaterialTheme.typography.labelSmall,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                )
                            }
                        }
                    }
                }
            }
        },
        confirmButton = {
            TextButton(onClick = onDismiss) { Text(stringResource(R.string.action_cancel)) }
        },
    )
}

@Composable
internal fun FlagBadge(code: String) {
    Canvas(
        modifier = Modifier
            .size(width = 22.dp, height = 15.dp)
            .clip(RoundedCornerShape(2.dp))
            .border(0.5.dp, Color.Black.copy(alpha = 0.2f), RoundedCornerShape(2.dp)),
    ) {
        drawFlag(code)
    }
}

private fun DrawScope.drawFlag(code: String) {
    val w = size.width
    val h = size.height
    when (code) {
        "en" -> {
            drawRect(Color(0xFF012169))
            drawLine(Color.White, Offset(0f, 0f), Offset(w, h), strokeWidth = h * 0.22f)
            drawLine(Color.White, Offset(w, 0f), Offset(0f, h), strokeWidth = h * 0.22f)
            drawLine(Color(0xFFC8102E), Offset(0f, 0f), Offset(w, h), strokeWidth = h * 0.10f)
            drawLine(Color(0xFFC8102E), Offset(w, 0f), Offset(0f, h), strokeWidth = h * 0.10f)
            drawRect(Color.White, Offset(w * 0.40f, 0f), Size(w * 0.20f, h))
            drawRect(Color.White, Offset(0f, h * 0.35f), Size(w, h * 0.30f))
            drawRect(Color(0xFFC8102E), Offset(w * 0.44f, 0f), Size(w * 0.12f, h))
            drawRect(Color(0xFFC8102E), Offset(0f, h * 0.41f), Size(w, h * 0.18f))
        }
        "de" -> hStripes(listOf(Color.Black, Color(0xFFDD0000), Color(0xFFFFCE00)))
        "da" -> nordicCross(Color(0xFFC60C30), Color.White)
        "es" -> {
            drawRect(Color(0xFFAA151B))
            drawRect(Color(0xFFF1BF00), Offset(0f, h * 0.25f), Size(w, h * 0.50f))
            drawRect(Color(0xFFAA151B), Offset(w * 0.23f, h * 0.38f), Size(w * 0.12f, h * 0.24f))
        }
        "fr" -> vStripes(listOf(Color(0xFF002395), Color.White, Color(0xFFED2939)))
        "it" -> vStripes(listOf(Color(0xFF009246), Color.White, Color(0xFFCE2B37)))
        "pt" -> {
            drawRect(Color(0xFF006600), Offset.Zero, Size(w * 0.4f, h))
            drawRect(Color(0xFFFF0000), Offset(w * 0.4f, 0f), Size(w * 0.6f, h))
            drawCircle(Color(0xFFFFCC00), radius = h * 0.20f, center = Offset(w * 0.4f, h * 0.5f))
            drawCircle(Color(0xFFFF0000), radius = h * 0.12f, center = Offset(w * 0.4f, h * 0.5f))
        }
        "nl" -> hStripes(listOf(Color(0xFFAE1C28), Color.White, Color(0xFF21468B)))
        "sv" -> nordicCross(Color(0xFF006AA7), Color(0xFFFECC00))
        "nb" -> {
            drawRect(Color(0xFFBA0C2F))
            drawRect(Color.White, Offset(w * 0.26f, 0f), Size(w * 0.18f, h))
            drawRect(Color.White, Offset(0f, h * 0.36f), Size(w, h * 0.28f))
            drawRect(Color(0xFF00205B), Offset(w * 0.305f, 0f), Size(w * 0.09f, h))
            drawRect(Color(0xFF00205B), Offset(0f, h * 0.43f), Size(w, h * 0.14f))
        }
        "fi" -> nordicCross(Color.White, Color(0xFF003580))
        "pl" -> hStripes(listOf(Color.White, Color(0xFFDC143C)))
        "cs" -> {
            hStripes(listOf(Color.White, Color(0xFFD7141A)))
            val tri = Path().apply { moveTo(0f, 0f); lineTo(w * 0.46f, h * 0.5f); lineTo(0f, h); close() }
            drawPath(tri, Color(0xFF11457E))
        }
        "tr" -> {
            drawRect(Color(0xFFE30A17))
            drawCircle(Color.White, radius = h * 0.25f, center = Offset(w * 0.39f, h * 0.5f))
            drawCircle(Color(0xFFE30A17), radius = h * 0.20f, center = Offset(w * 0.44f, h * 0.5f))
            val star = Path()
            val cx = w * 0.62f
            val cy = h * 0.5f
            val outer = h * 0.14f
            val inner = outer * 0.42f
            for (i in 0 until 10) {
                val r = if (i % 2 == 0) outer else inner
                val angle = -PI / 2.0 + i * PI / 5.0
                val px = cx + (r * cos(angle)).toFloat()
                val py = cy + (r * sin(angle)).toFloat()
                if (i == 0) star.moveTo(px, py) else star.lineTo(px, py)
            }
            star.close()
            drawPath(star, Color.White)
        }
        "ru" -> hStripes(listOf(Color.White, Color(0xFF0039A6), Color(0xFFD52B1E)))
        "uk" -> hStripes(listOf(Color(0xFF0057B7), Color(0xFFFFD700)))
        else -> drawRect(Color(0xFF2B6A5C))
    }
}

private fun DrawScope.hStripes(colors: List<Color>) {
    val stripe = size.height / colors.size
    colors.forEachIndexed { i, c -> drawRect(c, Offset(0f, i * stripe), Size(size.width, stripe + 0.5f)) }
}

private fun DrawScope.vStripes(colors: List<Color>) {
    val stripe = size.width / colors.size
    colors.forEachIndexed { i, c -> drawRect(c, Offset(i * stripe, 0f), Size(stripe + 0.5f, size.height)) }
}

private fun DrawScope.nordicCross(bg: Color, cross: Color) {
    drawRect(bg)
    drawRect(cross, Offset(size.width * 0.29f, 0f), Size(size.width * 0.13f, size.height))
    drawRect(cross, Offset(0f, size.height * 0.41f), Size(size.width, size.height * 0.18f))
}
