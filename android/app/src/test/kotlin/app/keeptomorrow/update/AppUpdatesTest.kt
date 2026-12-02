package app.keeptomorrow.update

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class AppUpdatesTest {

    private val manifest = """
        keeptomorrow-app 1
        versionCode 3
        versionName 1.0.0-beta.2
        file KeepTomorrow-3.apk
        size 8465717
        sha256 ${"a".repeat(64)}
    """.trimIndent()

    @Test
    fun readsTheManifest() {
        val parsed = AppUpdates.parse(manifest)!!
        assertEquals(3L, parsed.versionCode)
        assertEquals("1.0.0-beta.2", parsed.versionName)
        assertEquals("KeepTomorrow-3.apk", parsed.file)
        assertEquals(8465717L, parsed.size)
        assertEquals("a".repeat(64), parsed.sha256)
    }

    @Test
    fun refusesUnsafeOrBrokenManifests() {
        val broken = listOf(
            "keeptomorrow-app 1" to "keeptomorrow-app 2",
            "versionCode 3" to "versionCode x",
            "versionCode 3" to "versionCode 0",
            "versionCode 3\n" to "",
            "versionName 1.0.0-beta.2" to "versionName",
            "KeepTomorrow-3.apk" to "../KeepTomorrow-3.apk",
            "KeepTomorrow-3.apk" to "KeepTomorrow-3.apk/x",
            "KeepTomorrow-3.apk" to "https://example.org/KeepTomorrow-3.apk",
            "size 8465717" to "size 0",
            "size 8465717" to "size ${(64L shl 20) + 1}",
            "a".repeat(64) to "A".repeat(64),
            "a".repeat(64) to "a".repeat(63),
        )
        for ((field, value) in broken) assertNull("$field -> $value", AppUpdates.parse(manifest.replace(field, value)))
        assertNull(AppUpdates.parse(""))
    }

    @Test
    fun onlyEverUpdatesToAHigherVersion() {
        val parsed = AppUpdates.parse(manifest)!!
        assertTrue(AppUpdates.isNewer(parsed, installed = 2))
        assertFalse(AppUpdates.isNewer(parsed, installed = 3))
        assertFalse(AppUpdates.isNewer(parsed, installed = 4))
    }
}
