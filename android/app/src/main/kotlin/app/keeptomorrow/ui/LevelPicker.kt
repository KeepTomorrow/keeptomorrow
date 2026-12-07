package app.keeptomorrow.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedCard
import androidx.compose.material3.Slider
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import app.keeptomorrow.BuildConfig
import app.keeptomorrow.lock.RestrictionLevel
import kotlin.math.roundToInt

private data class FeatureRow(val label: String, val light: Boolean, val standard: Boolean, val strict: Boolean)

private val COMPARISON_ROWS = listOf(
    FeatureRow("700,000+ gambling sites blocked", true, true, true),
    FeatureRow("Extra categories (crypto, trading, skins)", true, true, true),
    FeatureRow("No account removal or pairing", true, true, false),
    FeatureRow("7-day wait or trusted-person PIN", false, true, true),
    FeatureRow("Trusted-person email alerts", false, true, true),
    FeatureRow("Blocks uninstall, Safe Mode & Private DNS", false, false, true),
    FeatureRow("Suspends bypass apps (Tor, Opera, etc.)", false, false, true),
)

fun levelTitle(level: RestrictionLevel) = when (level) {
    RestrictionLevel.LIGHT -> "Light"
    RestrictionLevel.STANDARD -> "Standard"
    RestrictionLevel.STRICT -> "Strict"
}

fun levelSummary(level: RestrictionLevel) = when (level) {
    RestrictionLevel.LIGHT ->
        "Simple local VPN filter. No account removal or pairing, and you can switch it off or uninstall anytime."
    RestrictionLevel.STANDARD ->
        "Local VPN filter with a 7-day wait or trusted-person PIN and optional email alerts, without device-owner setup."
    RestrictionLevel.STRICT ->
        "Full device-owner lock. Blocks uninstalling, Safe Mode, factory reset, Private DNS changes and bypass apps."
}

/**
 * A three-stop level slider above a side-by-side plan comparison table.
 * Every level is free; users choose how much control to hand over.
 */
@Composable
fun LevelPicker(
    selected: RestrictionLevel,
    minLevel: RestrictionLevel = RestrictionLevel.LIGHT,
    maxLevel: RestrictionLevel = if (BuildConfig.SUPPORTS_STRICT) RestrictionLevel.STRICT else RestrictionLevel.STANDARD,
    onSelect: (RestrictionLevel) -> Unit,
) {
    val allowed = RestrictionLevel.entries.filter { it in minLevel..maxLevel }
    val pick = { target: RestrictionLevel -> if (target in allowed) onSelect(target) }

    Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
        Slider(
            value = selected.ordinal.toFloat(),
            onValueChange = { raw ->
                val clamped = raw.roundToInt().coerceIn(minLevel.ordinal, maxLevel.ordinal)
                pick(RestrictionLevel.entries[clamped])
            },
            valueRange = 0f..2f,
            steps = 1,
            modifier = Modifier.fillMaxWidth(),
        )
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
            for (level in RestrictionLevel.entries) {
                val enabled = level in allowed
                val active = level == selected
                Text(
                    levelTitle(level),
                    modifier = Modifier
                        .clip(RoundedCornerShape(8.dp))
                        .clickable(enabled = enabled) { pick(level) }
                        .padding(horizontal = 8.dp, vertical = 4.dp),
                    fontWeight = if (active) FontWeight.Bold else FontWeight.Normal,
                    color = when {
                        !enabled -> MaterialTheme.colorScheme.onSurfaceVariant.copy(alpha = 0.45f)
                        active -> MaterialTheme.colorScheme.primary
                        else -> MaterialTheme.colorScheme.onSurface
                    },
                    style = MaterialTheme.typography.bodyMedium,
                )
            }
        }

        Paragraph(levelSummary(selected))

        OutlinedCard(Modifier.fillMaxWidth()) {
            Column(Modifier.padding(vertical = 8.dp)) {
                Row(
                    Modifier.fillMaxWidth().padding(horizontal = 12.dp, vertical = 6.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(
                        "Protection",
                        Modifier.weight(2.1f),
                        fontWeight = FontWeight.Bold,
                        style = MaterialTheme.typography.labelMedium,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                    for (level in RestrictionLevel.entries) {
                        val enabled = level in allowed
                        val active = level == selected
                        val sub = when {
                            level == RestrictionLevel.STRICT && !BuildConfig.SUPPORTS_STRICT -> "Direct"
                            enabled -> "Free"
                            else -> "Locked"
                        }
                        Column(
                            Modifier
                                .weight(1f)
                                .clip(RoundedCornerShape(8.dp))
                                .background(if (active) MaterialTheme.colorScheme.primaryContainer else Color.Transparent)
                                .clickable(enabled = enabled) { pick(level) }
                                .padding(vertical = 4.dp),
                            horizontalAlignment = Alignment.CenterHorizontally,
                        ) {
                            Text(
                                levelTitle(level),
                                fontWeight = FontWeight.Bold,
                                style = MaterialTheme.typography.labelMedium,
                                color = if (enabled) MaterialTheme.colorScheme.onSurface else MaterialTheme.colorScheme.onSurfaceVariant.copy(alpha = 0.5f),
                                textAlign = TextAlign.Center,
                            )
                            Text(
                                sub,
                                style = MaterialTheme.typography.labelSmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                textAlign = TextAlign.Center,
                            )
                        }
                    }
                }
                for (row in COMPARISON_ROWS) {
                    HorizontalDivider(Modifier.padding(horizontal = 12.dp))
                    Row(
                        Modifier.fillMaxWidth().padding(horizontal = 12.dp, vertical = 8.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Text(row.label, Modifier.weight(2.1f), style = MaterialTheme.typography.bodySmall)
                        val marks = listOf(row.light, row.standard, row.strict)
                        marks.forEachIndexed { i, on ->
                            val level = RestrictionLevel.entries[i]
                            val active = level == selected
                            val enabled = level in allowed
                            Text(
                                if (on) "Yes" else "-",
                                Modifier
                                    .weight(1f)
                                    .clip(RoundedCornerShape(6.dp))
                                    .background(if (active) MaterialTheme.colorScheme.primaryContainer.copy(alpha = 0.6f) else Color.Transparent)
                                    .padding(vertical = 2.dp),
                                textAlign = TextAlign.Center,
                                fontWeight = if (on && active) FontWeight.Bold else FontWeight.Normal,
                                color = when {
                                    !enabled || !on -> MaterialTheme.colorScheme.onSurfaceVariant.copy(alpha = 0.5f)
                                    else -> MaterialTheme.colorScheme.onSurface
                                },
                                style = MaterialTheme.typography.bodySmall,
                            )
                        }
                    }
                }
            }
        }

        if (!BuildConfig.SUPPORTS_STRICT) {
            Text(
                "Want Strict (device-owner) protection? Google Play doesn't allow device-owner apps. Get the direct APK for free at keeptomorrow.app/get-android.",
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
        }
    }
}
