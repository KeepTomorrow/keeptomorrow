package app.keeptomorrow.ui

import android.content.Context
import androidx.annotation.StringRes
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
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import app.keeptomorrow.BuildConfig
import app.keeptomorrow.R
import app.keeptomorrow.lock.RestrictionLevel
import kotlin.math.roundToInt

private data class FeatureRow(@StringRes val labelRes: Int, val light: Boolean, val standard: Boolean, val strict: Boolean)

private val COMPARISON_ROWS = listOf(
    FeatureRow(R.string.level_row_sites, true, true, true),
    FeatureRow(R.string.level_row_categories, true, true, true),
    FeatureRow(R.string.level_row_no_accounts, true, true, false),
    FeatureRow(R.string.level_row_unlock, false, true, true),
    FeatureRow(R.string.level_row_alerts, false, true, true),
    FeatureRow(R.string.level_row_strict, false, false, true),
    FeatureRow(R.string.level_row_bypass, false, false, true),
)

@StringRes
fun levelTitleRes(level: RestrictionLevel) = when (level) {
    RestrictionLevel.LIGHT -> R.string.level_light
    RestrictionLevel.STANDARD -> R.string.level_standard
    RestrictionLevel.STRICT -> R.string.level_strict
}

@StringRes
fun levelSummaryRes(level: RestrictionLevel) = when (level) {
    RestrictionLevel.LIGHT -> R.string.level_light_summary
    RestrictionLevel.STANDARD -> R.string.level_standard_summary
    RestrictionLevel.STRICT -> R.string.level_strict_summary
}

@Composable
fun levelTitle(level: RestrictionLevel): String = stringResource(levelTitleRes(level))

fun levelTitle(context: Context, level: RestrictionLevel): String = context.getString(levelTitleRes(level))

@Composable
fun levelSummary(level: RestrictionLevel): String = stringResource(levelSummaryRes(level))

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
                        stringResource(R.string.level_col_protection),
                        Modifier.weight(1.6f),
                        fontWeight = FontWeight.Bold,
                        style = MaterialTheme.typography.labelMedium,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                    for (level in RestrictionLevel.entries) {
                        val enabled = level in allowed
                        val active = level == selected
                        val title = levelTitle(level)
                        val sub = stringResource(
                            when {
                                level == RestrictionLevel.STRICT && !BuildConfig.SUPPORTS_STRICT -> R.string.level_sub_direct
                                enabled -> R.string.level_sub_free
                                else -> R.string.level_sub_locked
                            },
                        )
                        Column(
                            Modifier
                                .weight(1f)
                                .clip(RoundedCornerShape(8.dp))
                                .background(if (active) MaterialTheme.colorScheme.primaryContainer else Color.Transparent)
                                .clickable(enabled = enabled) { pick(level) }
                                .padding(horizontal = 2.dp, vertical = 4.dp),
                            horizontalAlignment = Alignment.CenterHorizontally,
                        ) {
                            Text(
                                title,
                                fontWeight = FontWeight.Bold,
                                style = MaterialTheme.typography.labelMedium.copy(
                                    fontSize = if (title.length > 9) 10.5.sp else MaterialTheme.typography.labelMedium.fontSize,
                                ),
                                color = if (enabled) MaterialTheme.colorScheme.onSurface else MaterialTheme.colorScheme.onSurfaceVariant.copy(alpha = 0.5f),
                                textAlign = TextAlign.Center,
                                maxLines = 1,
                                softWrap = false,
                                overflow = TextOverflow.Ellipsis,
                            )
                            Text(
                                sub,
                                style = MaterialTheme.typography.labelSmall.copy(
                                    fontSize = if (sub.length > 7) 10.sp else MaterialTheme.typography.labelSmall.fontSize,
                                ),
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                textAlign = TextAlign.Center,
                                maxLines = 1,
                                softWrap = false,
                                overflow = TextOverflow.Ellipsis,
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
                        Text(stringResource(row.labelRes), Modifier.weight(1.6f), style = MaterialTheme.typography.bodySmall)
                        val marks = listOf(row.light, row.standard, row.strict)
                        marks.forEachIndexed { i, on ->
                            val level = RestrictionLevel.entries[i]
                            val active = level == selected
                            val enabled = level in allowed
                            Text(
                                stringResource(if (on) R.string.label_yes else R.string.label_dash),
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
                stringResource(R.string.level_play_strict_note),
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
        }
    }
}
