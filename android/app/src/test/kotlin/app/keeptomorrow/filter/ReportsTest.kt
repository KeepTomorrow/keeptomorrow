package app.keeptomorrow.filter

import app.keeptomorrow.FakeServer
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class ReportsTest {

    @Test
    fun findsTheDomainInWhatWasTyped() {
        assertEquals("example.org", Reports.domainFrom("example.org"))
        assertEquals("www.example.org", Reports.domainFrom("  WWW.Example.org. "))
        assertEquals("shop.example.org", Reports.domainFrom("https://shop.example.org/a/b?c=d#e"))
        assertEquals("example.org", Reports.domainFrom("http://user@example.org:8080/"))
        assertEquals("example.org", Reports.domainFrom("Look: https://example.org/x"))
        assertEquals("example.org", Reports.domainFrom("<https://example.org/x>"))
        assertEquals("example.org", Reports.domainFrom("(https://example.org/x)"))
        assertEquals("example.org", Reports.domainFrom("\"https://example.org/x\""))
    }

    @Test
    fun ignoresLinksInsideTheLink() {
        assertEquals("example.org", Reports.domainFrom("example.org/login?next=https://example.com"))
        assertEquals("example.org", Reports.domainFrom("https://example.org/?next=https://example.com"))
    }

    @Test
    fun rejectsWhatIsNoDomain() {
        assertNull(Reports.domainFrom(""))
        assertNull(Reports.domainFrom("example"))
        assertNull(Reports.domainFrom("not a site.com"))
        assertNull(Reports.domainFrom("ex\"ample.org"))
    }

    @Test
    fun sendsOnlyTheDomain() {
        FakeServer { 204 to "" }.use { server ->
            assertTrue(Reports.send("example.org", "${server.url}/api/report"))
            val request = server.requests.single()
            assertEquals("POST /api/report", request.toString())
            assertTrue("User-Agent: KeepTomorrow" in request.headers) // Not the default, which names the phone.
            assertTrue(request.headers.none { it.startsWith("Authorization") })
            assertEquals("""{"domain":"example.org"}""", request.body)
        }
    }
}
