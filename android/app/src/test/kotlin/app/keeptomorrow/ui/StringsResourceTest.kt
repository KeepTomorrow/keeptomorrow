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

    private val locales = listOf("de", "da", "ru")
    private val placeholderRegex = Regex("""%\d+\$[sd]""")

    private val forbiddenByLocale = mapOf(
        "en" to Regex("""\b(treatment|therapy|therapeutic|relapse prevention|cure|guarantee[sd]? (it|that))\b""", RegexOption.IGNORE_CASE),
        "de" to Regex("""\b(behandlung|therapie|therapeutisch\w*|rückfallprävention|heilung|heilt|garantiert\w*)\b""", RegexOption.IGNORE_CASE),
        "da" to Regex("""\b(behandling|terapi|terapeutisk\w*|tilbagefaldsforebyggelse|helbredelse|helbreder|garanterer)\b""", RegexOption.IGNORE_CASE),
        "ru" to Regex("""(?:^|[^\w\u0400-\u04ff])(лечени[еяюй]|терапи[яиюей]|терапевтическ\w*|исцелени[ея]|вылечит\w*|гарантиру\w*)(?=$|[^\w\u0400-\u04ff])""", RegexOption.IGNORE_CASE),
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
            val expectedQuantities = if (code == "ru") setOf("one", "few", "many", "other") else setOf("one", "other")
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
        }
    }
}
