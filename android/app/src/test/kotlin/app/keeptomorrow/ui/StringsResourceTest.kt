package app.keeptomorrow.ui

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File
import javax.xml.parsers.DocumentBuilderFactory

/**
 * Checks that every Android translation catalog matches the base English strings.xml:
 * complete keys, matching format placeholders, required CLDR plural forms, no em dashes,
 * and no medical/clinical wording claims.
 */
class StringsResourceTest {

    private val locales = listOf("de", "da", "es", "fr", "it", "pt", "nl", "sv", "nb", "fi", "pl", "cs", "tr", "ru", "uk")
    private val fourFormPlurals = setOf("ru", "uk", "pl", "cs")
    private val placeholderRegex = Regex("""%\d+\$[sd]""")

    private val forbiddenByLocale = mapOf(
        "en" to Regex("""\b(treatment|therapy|therapeutic|relapse prevention|cure|guarantee[sd]? (it|that))\b""", RegexOption.IGNORE_CASE),
        "de" to Regex("""\b(behandlung|therapie|therapeutisch\w*|rückfallprävention|heilung|heilt|garantiert\w*)\b""", RegexOption.IGNORE_CASE),
        "da" to Regex("""\b(behandling|terapi|terapeutisk\w*|tilbagefaldsforebyggelse|helbredelse|helbreder|garanterer)\b""", RegexOption.IGNORE_CASE),
        "es" to Regex("""\b(tratamiento|terapia|terapéutic\w*|prevención de recaídas|cura\b|curación|garantiza\w*)\b""", RegexOption.IGNORE_CASE),
        "fr" to Regex("""\b(traitement|thérapie|thérapeutique\w*|prévention des rechutes|guérison|guérit|garantit|garantissent)\b""", RegexOption.IGNORE_CASE),
        "it" to Regex("""\b(trattamento|terapia|terapeutic\w*|prevenzione delle ricadute|guarigione|guarisce|garantisce|garantiscono)\b""", RegexOption.IGNORE_CASE),
        "pt" to Regex("""\b(tratamento|terapia|terapêutic\w*|prevenção de recaídas|cura\b|curar|garante\w*)\b""", RegexOption.IGNORE_CASE),
        "nl" to Regex("""\b(behandeling|therapie|therapeutisch\w*|terugvalpreventie|genezing|geneest|garandeert|garanderen)\b""", RegexOption.IGNORE_CASE),
        "sv" to Regex("""\b(behandling|terapi|terapeutisk\w*|återfallsprevention|botemedel|botar|garanterar)\b""", RegexOption.IGNORE_CASE),
        "nb" to Regex("""\b(behandling|terapi|terapeutisk\w*|tilbakefallsforebygging|helbredelse|helbreder|garanterer)\b""", RegexOption.IGNORE_CASE),
        "fi" to Regex("""\b(hoito|hoitoa|hoitoon|terapia|terapiaa|terapian|terapeuttin\w*|parantaa|parannuskeino|takaa)\b""", RegexOption.IGNORE_CASE),
        "pl" to Regex("""\b(leczeni\w*|terapi\w*|terapeutyczn\w*|wylecz\w*|uzdrowi\w*|gwarantuj\w*)\b""", RegexOption.IGNORE_CASE),
        "cs" to Regex("""\b(léčb\w*|léčen\w*|terapi\w*|terapeutick\w*|vyléč\w*|zaručuj\w*|garantuj\w*)\b""", RegexOption.IGNORE_CASE),
        "tr" to Regex("""\b(tedavi\w*|terapi\w*|iyileştir\w*|garanti ed\w*)\b""", RegexOption.IGNORE_CASE),
        "ru" to Regex("""(?:^|[^\w\u0400-\u04ff])(лечени[еяюй]|терапи[яиюей]|терапевтическ\w*|исцелени[ея]|вылечит\w*|гарантиру\w*)(?=$|[^\w\u0400-\u04ff])""", RegexOption.IGNORE_CASE),
        "uk" to Regex("""(?:^|[^\w\u0400-\u04ff])(лікуванн\w*|терапі\w*|терапевтич\w*|виліку\w*|зцілен\w*|гаранту\w*)(?=$|[^\w\u0400-\u04ff])""", RegexOption.IGNORE_CASE),
    )

    private data class Catalog(
        val strings: Map<String, String>,
        val plurals: Map<String, Map<String, String>>,
    )

    private fun parse(file: File): Catalog {
        val doc = DocumentBuilderFactory.newInstance().newDocumentBuilder().parse(file)
        val strings = mutableMapOf<String, String>()
        val stringNodes = doc.getElementsByTagName("string")
        for (i in 0 until stringNodes.length) {
            val el = stringNodes.item(i)
            val name = el.attributes.getNamedItem("name").nodeValue
            strings[name] = el.textContent
        }
        val plurals = mutableMapOf<String, Map<String, String>>()
        val pluralNodes = doc.getElementsByTagName("plurals")
        for (i in 0 until pluralNodes.length) {
            val el = pluralNodes.item(i)
            val name = el.attributes.getNamedItem("name").nodeValue
            val items = mutableMapOf<String, String>()
            val children = el.childNodes
            for (j in 0 until children.length) {
                val child = children.item(j)
                if (child.nodeName == "item") {
                    items[child.attributes.getNamedItem("quantity").nodeValue] = child.textContent
                }
            }
            plurals[name] = items
        }
        return Catalog(strings, plurals)
    }

    private fun placeholders(text: String) = placeholderRegex.findAll(text).map { it.value }.sorted().toList()

    private fun checkSet(baseDir: File) {
        val baseFile = File(baseDir, "values/strings.xml")
        assertTrue("Missing ${baseFile.path}", baseFile.exists())
        val base = parse(baseFile)
        checkContent("en", baseFile, base)

        for (code in locales) {
            val locFile = File(baseDir, "values-$code/strings.xml")
            assertTrue("Missing ${locFile.path}", locFile.exists())
            val loc = parse(locFile)
            assertEquals("[$code] string keys mismatch in ${locFile.path}", base.strings.keys, loc.strings.keys)
            assertEquals("[$code] plural keys mismatch in ${locFile.path}", base.plurals.keys, loc.plurals.keys)

            for ((key, enVal) in base.strings) {
                val trVal = loc.strings.getValue(key)
                assertTrue("[$code] blank string $key", trVal.isNotBlank())
                assertEquals("[$code] placeholders mismatch for $key", placeholders(enVal), placeholders(trVal))
            }
            val expectedQuantities = if (code in fourFormPlurals) setOf("one", "few", "many", "other") else setOf("one", "other")
            for ((key, enItems) in base.plurals) {
                val trItems = loc.plurals.getValue(key)
                assertEquals("[$code] plural quantities for $key", expectedQuantities, trItems.keys)
                val expectedPh = placeholders(enItems.getValue("other"))
                for ((qty, trVal) in trItems) {
                    assertTrue("[$code] blank plural $key/$qty", trVal.isNotBlank())
                    assertEquals("[$code] placeholders mismatch for $key/$qty", expectedPh, placeholders(trVal))
                }
            }
            checkContent(code, locFile, loc)
        }
    }

    private fun checkContent(code: String, file: File, catalog: Catalog) {
        val raw = file.readText()
        assertFalse("[$code] em dash in ${file.path}", '\u2014' in raw)
        val forbidden = forbiddenByLocale.getValue(code)
        for ((key, text) in catalog.strings) {
            val hit = forbidden.find(text)
            assertTrue("[$code] forbidden word '${hit?.value}' in $key", hit == null)
        }
        for ((key, items) in catalog.plurals) {
            for ((qty, text) in items) {
                val hit = forbidden.find(text)
                assertTrue("[$code] forbidden word '${hit?.value}' in $key/$qty", hit == null)
            }
        }
    }

    @Test
    fun mainAndPlayStringResourcesStayCompleteAndSafe() {
        checkSet(File("src/main/res"))
        checkSet(File("src/play/res"))
    }

    @Test
    fun localesConfigListsEveryLocale() {
        val config = File("src/main/res/xml/locales_config.xml").readText()
        for (code in listOf("en") + locales) {
            assertTrue("locales_config.xml missing $code", "android:name=\"$code\"" in config)
            assertTrue("AppLocale.ALL missing $code", AppLocale.ALL.any { it.code == code })
        }
        assertTrue(AppLocale.filter("pol").any { it.code == "pl" })
        assertTrue(AppLocale.filter("norsk").any { it.code == "nb" })
        assertTrue(AppLocale.filter("cestina").any { it.code == "cs" })
        assertEquals("nb", AppLocale.normalize("no-NO"))
    }
}
