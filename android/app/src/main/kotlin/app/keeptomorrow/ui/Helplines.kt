package app.keeptomorrow.ui

import android.content.Intent
import android.net.Uri
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import app.keeptomorrow.R

data class Helpline(val name: String, val host: String, val url: String)

/** Verified, free, independent gambling support resources per UI locale. Zero tracking. */
object Helplines {
    private val BY_LOCALE: Map<String, List<Helpline>> = mapOf(
        "en" to listOf(
            Helpline("GamCare (UK)", "gamcare.org.uk", "https://www.gamcare.org.uk/"),
            Helpline("NCPG Helpline (US)", "ncpgambling.org", "https://www.ncpgambling.org/"),
            Helpline("Gambling Help Online (AU)", "gamblinghelponline.org.au", "https://www.gamblinghelponline.org.au/"),
        ),
        "de" to listOf(
            Helpline("Check-dein-Spiel (BIÖG)", "check-dein-spiel.de", "https://www.check-dein-spiel.de/"),
            Helpline(
                "OASIS Spielersperrsystem (DE)",
                "rp-darmstadt.hessen.de",
                "https://rp-darmstadt.hessen.de/sicherheit-und-kommunales/gluecksspiel/spielersperrsystem-oasis",
            ),
        ),
        "da" to listOf(
            Helpline("StopSpillet", "stopspillet.dk", "https://www.stopspillet.dk/"),
            Helpline("Center for Ludomani", "ludomani.dk", "https://ludomani.dk/"),
        ),
        "es" to listOf(
            Helpline("FEJAR", "fejar.org", "https://fejar.org/"),
            Helpline("JugarBien.es (DGOJ)", "jugarbien.es", "https://www.jugarbien.es/"),
        ),
        "fr" to listOf(
            Helpline("Joueurs Info Service", "joueurs-info-service.fr", "https://www.joueurs-info-service.fr/"),
        ),
        "it" to listOf(
            Helpline("ISS Telefono Verde Azzardo", "iss.it", "https://www.iss.it/"),
        ),
        "pt" to listOf(
            Helpline("ICAD Linha Vida", "icad.pt", "https://www.icad.pt/"),
        ),
        "nl" to listOf(
            Helpline("OpenOverGokken", "openovergokken.nl", "https://www.openovergokken.nl/"),
        ),
        "sv" to listOf(
            Helpline("Stödlinjen", "stodlinjen.se", "https://www.stodlinjen.se/"),
        ),
        "nb" to listOf(
            Helpline("Hjelpelinjen", "hjelpelinjen.no", "https://www.hjelpelinjen.no/"),
        ),
        "fi" to listOf(
            Helpline("Peluuri", "peluuri.fi", "https://www.peluuri.fi/"),
        ),
        "pl" to listOf(
            Helpline("Telefon Zaufania", "uzaleznieniabehawioralne.pl", "https://uzaleznieniabehawioralne.pl/"),
        ),
        "cs" to listOf(
            Helpline("Národní linka pro odvykání", "chciodvykat.cz", "https://www.chciodvykat.cz/"),
        ),
        "tr" to listOf(
            Helpline("YEDAM", "yedam.org.tr", "https://www.yedam.org.tr/"),
        ),
    )

    private val INTERNATIONAL = Helpline(
        "Gordon Moody (International)",
        "gordonmoody.org.uk",
        "https://gordonmoody.org.uk/gambling-therapy/",
    )

    fun guideUrl(localeCode: String): String {
        val code = AppLocale.normalize(localeCode)
        return if (code == "en") "https://keeptomorrow.app/block-gambling-sites"
        else "https://keeptomorrow.app/$code/block-gambling-sites"
    }

    fun forLocale(localeCode: String): List<Helpline> {
        val code = AppLocale.normalize(localeCode)
        return BY_LOCALE[code].orEmpty() + INTERNATIONAL
    }
}

@Composable
fun HelpDialog(onDismiss: () -> Unit) {
    val context = LocalContext.current
    val localeCode = AppLocale.currentCode(context)
    val items = Helplines.forLocale(localeCode)
    val guideUrl = Helplines.guideUrl(localeCode)

    fun openUrl(url: String) {
        runCatching {
            context.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(url)))
        }
    }

    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(stringResource(R.string.help_title)) },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                Text(stringResource(R.string.help_intro), style = MaterialTheme.typography.bodyMedium)
                for (item in items) {
                    OutlinedButton(
                        onClick = { openUrl(item.url) },
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Column(Modifier.fillMaxWidth()) {
                            Text(item.name, fontWeight = FontWeight.SemiBold)
                            Text(item.host, style = MaterialTheme.typography.bodySmall)
                        }
                    }
                }
                Text(
                    stringResource(R.string.help_self_exclusion_note),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                OutlinedButton(
                    onClick = { openUrl(guideUrl) },
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Column(Modifier.fillMaxWidth()) {
                        Text(stringResource(R.string.help_self_exclusion), fontWeight = FontWeight.SemiBold)
                        Text("keeptomorrow.app", style = MaterialTheme.typography.bodySmall)
                    }
                }
                Text(
                    stringResource(R.string.help_privacy),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
        },
        confirmButton = {
            TextButton(onClick = onDismiss) { Text(stringResource(R.string.action_close)) }
        },
    )
}
