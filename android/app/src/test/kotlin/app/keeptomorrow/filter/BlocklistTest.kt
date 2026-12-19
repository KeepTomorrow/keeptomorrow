package app.keeptomorrow.filter

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.nio.ByteBuffer

class BlocklistTest {

    private val list = Blocklist.Builder().add(
        sequenceOf(
            "# comment",
            "csgoroll.com",
            "0.0.0.0 rustclash.com",
            "||key-drop.com^",
            "*.bandit.camp",
            "127.0.0.1 localhost",
            "",
        )
    ).build()

    @Test
    fun readsAllFormatsAndSkipsNoise() {
        assertEquals(4, list.size)
    }

    @Test
    fun matchesAppsByExactPackageName() {
        val apps = Blocklist.Builder().add(sequenceOf("com.bet365Wrapper.Bet365_Application", "com.example.casino")).build()
        assertTrue(apps.hasExactly("com.bet365Wrapper.Bet365_Application"))
        assertTrue(apps.hasExactly("com.example.casino"))
        assertFalse(apps.hasExactly("com.example")) // A package name's "parent" is another app.
        assertFalse(apps.hasExactly("com.example.casino.helper"))
        assertFalse(apps.hasExactly("com.android.chrome"))
    }

    @Test
    fun blocksListedDomainsAndSubdomains() {
        assertTrue(list.isBlocked("csgoroll.com"))
        assertTrue(list.isBlocked("www.csgoroll.com"))
        assertTrue(list.isBlocked("api.eu.rustclash.com"))
        assertTrue(list.isBlocked("key-drop.com"))
        assertTrue(list.isBlocked("bandit.camp"))
    }

    @Test
    fun ignoresCaseAndTrailingDot() {
        assertTrue(list.isBlocked("WWW.CSGOROLL.COM."))
    }

    @Test
    fun doesNotBlockParentsOrLookalikes() {
        assertFalse(list.isBlocked("com"))
        assertFalse(list.isBlocked("notcsgoroll.com"))
        assertFalse(list.isBlocked("csgoroll.com.example.org"))
        assertFalse(list.isBlocked("example.com"))
    }

    @Test
    fun rejectsInvalidNames() {
        assertNull(Blocklist.normalize("localhost"))
        assertNull(Blocklist.normalize("bad domain.com"))
        assertNull(Blocklist.normalize(""))
    }

    @Test
    fun hashMatchesTheOtherTools() {
        // The same value is checked in scripts/hash_lists.py and the Windows tests.
        assertEquals(0xee7160631269bf51uL.toLong(), Blocklist.hash("example.org"))
    }

    @Test
    fun readsHashFiles() {
        val bytes = ByteBuffer.allocate(8).putLong(Blocklist.hash("example.org")).array()
        val hashed = Blocklist.Builder().addFile("own.hashes", bytes.inputStream()).build()
        assertTrue(hashed.isBlocked("www.example.org"))
        assertFalse(hashed.isBlocked("example.com"))
    }
}
