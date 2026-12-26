package app.keeptomorrow.filter

import app.keeptomorrow.lock.LockState
import app.keeptomorrow.ui.AppLocale
import app.keeptomorrow.ui.Helplines
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class CustomDomainsTest {

    @Test
    fun parsesPlainDomainsAndUrls() {
        assertEquals("mirror-site.example", CustomDomains.parse("mirror-site.example"))
        assertEquals("www.mirror-site.example", CustomDomains.parse("  https://WWW.Mirror-Site.Example/play?a=1 "))
        assertNull(CustomDomains.parse(""))
        assertNull(CustomDomains.parse("localhost"))
        assertNull(CustomDomains.parse("not a domain.com"))
    }

    @Test
    fun rejectsKeepTomorrowsOwnDomain() {
        assertNull(CustomDomains.parse("keeptomorrow.app"))
        assertNull(CustomDomains.parse("https://www.keeptomorrow.app/download"))
        assertNull(CustomDomains.parse("api.keeptomorrow.app"))
        assertEquals("notkeeptomorrow.app", CustomDomains.parse("notkeeptomorrow.app"))
    }

    @Test
    fun removalRequiresApprovalFlag() {
        assertFalse(CustomDomains.canRemove(approved = false))
        assertTrue(CustomDomains.canRemove(approved = true))
    }

    @Test
    fun customDomainsIntegrateIntoBlocklist() {
        val custom = listOf("mirror.example", "new-crash.test").mapNotNull(CustomDomains::parse)
        val list = Blocklist.Builder().add(custom.asSequence()).build()
        assertTrue(list.isBlocked("mirror.example"))
        assertTrue(list.isBlocked("play.mirror.example"))
        assertTrue(list.isBlocked("new-crash.test"))
        assertFalse(list.isBlocked("whatsapp.com"))
    }

    @Test
    fun protectedDaysCountsWholeDaysSafely() {
        val day = 24 * 60 * 60 * 1000L
        assertEquals(0, LockState(locked = true, lockedAt = 0L).protectedDays(now = 10 * day))
        assertEquals(0, LockState(locked = true, lockedAt = 5 * day).protectedDays(now = 5 * day + 23 * 3600 * 1000L))
        assertEquals(1, LockState(locked = true, lockedAt = 5 * day).protectedDays(now = 6 * day))
        assertEquals(14, LockState(locked = true, lockedAt = 5 * day).protectedDays(now = 19 * day + 1234))
        assertEquals(0, LockState(locked = true, lockedAt = 10 * day).protectedDays(now = 9 * day))
    }

    @Test
    fun helplinesHaveValidHttpsUrlsForEveryLocale() {
        for (lang in AppLocale.ALL) {
            val items = Helplines.forLocale(lang.code)
            assertTrue("No helplines for ${lang.code}", items.isNotEmpty())
            for (item in items) {
                assertTrue("Expected https URL for ${item.name}", item.url.startsWith("https://"))
                assertFalse("Em dash in helpline ${item.name}", '\u2014' in item.name)
            }
            val guide = Helplines.guideUrl(lang.code)
            assertTrue("Expected https guide URL for ${lang.code}", guide.startsWith("https://keeptomorrow.app/"))
        }
        assertEquals("https://keeptomorrow.app/block-gambling-sites", Helplines.guideUrl("en"))
        assertEquals("https://keeptomorrow.app/de/block-gambling-sites", Helplines.guideUrl("de"))
        assertEquals("https://keeptomorrow.app/da/block-gambling-sites", Helplines.guideUrl("da"))
    }
}
