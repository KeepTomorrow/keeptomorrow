package app.keeptomorrow.setup

import android.net.nsd.NsdManager
import app.keeptomorrow.setup.AdbDiscovery.ResolveFailed
import app.keeptomorrow.setup.AdbDiscovery.Services
import kotlinx.coroutines.CoroutineStart
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.net.Inet6Address
import java.net.InetAddress

class AdbDiscoveryTest {

    /** Services found in this order, so the last one is the newest. */
    private fun services(vararg names: String) = Services<String>().apply { names.forEach { found(it, it) } }

    @Test
    fun keepsWhatIsSeenNowNewestFirst() {
        val services = services("a", "b", "c")
        services.lost("b")
        services.found("a", "a on a new port") // Wireless debugging restarted.
        assertEquals(listOf("a on a new port", "c"), services.seen.value.map { it.service })
    }

    @Test
    fun retriesBusyResolvesAndMovesOnFromFailedOnes() = runBlocking {
        val tries = mutableListOf<String>()
        var busy = 2
        val endpoint = AdbDiscovery.firstEndpoint(services("this phone", "other phone", "gone")) { service ->
            tries += service
            when {
                service == "gone" -> throw ResolveFailed(NsdManager.FAILURE_INTERNAL_ERROR)
                service == "this phone" && busy-- > 0 -> throw ResolveFailed(NsdManager.FAILURE_ALREADY_ACTIVE)
                service == "this phone" -> "this phone:37000"
                else -> null
            }
        }
        assertEquals("this phone:37000", endpoint)
        assertEquals(listOf("gone", "other phone", "this phone", "this phone", "this phone"), tries)
    }

    @Test
    fun givesUpOnAServiceThatNeverAnswers() = runBlocking {
        var cancelled = false
        val endpoint = AdbDiscovery.firstEndpoint(services("this phone", "left the Wi-Fi")) { service ->
            if (service == "left the Wi-Fi") try { awaitCancellation() } finally { cancelled = true }
            "this phone:37000"
        }
        assertEquals("this phone:37000", endpoint)
        assertTrue(cancelled) // Which stops its resolve, or replaces the NsdManager stuck with it.
    }

    @Test
    fun waitsForAServiceFoundLater() = runBlocking {
        val services = Services<String>()
        val endpoint = async(start = CoroutineStart.UNDISPATCHED) { AdbDiscovery.firstEndpoint(services) { "$it:37000" } }
        services.found("this phone", "this phone") // Wireless debugging switched on.
        assertEquals("this phone:37000", endpoint.await())
    }

    @Test
    fun triesAServiceOnlyOnce() = runBlocking {
        val tries = mutableListOf<String>()
        val services = services("other phone")
        val endpoint = async(start = CoroutineStart.UNDISPATCHED) {
            AdbDiscovery.firstEndpoint(services) { service ->
                tries += service
                service.takeIf { tries.size > 1 }
            }
        }
        services.found("this phone", "this phone")
        assertEquals("this phone", endpoint.await())
        assertEquals(listOf("other phone", "this phone"), tries)
    }

    @Test
    fun triesAServiceAgainOnceItIsFoundAgain() = runBlocking {
        val services = services("this phone")
        val endpoint = AdbDiscovery.firstEndpoint(services) { service ->
            if (service != "this phone") return@firstEndpoint service
            services.found("this phone", "on a new port") // Wireless debugging restarted while we asked.
            null
        }
        assertEquals("on a new port", endpoint)
    }

    @Test
    fun connectsThroughOurOwnCopyOfTheAddress() {
        val wifi = InetAddress.getByName("192.168.1.20")
        val linkLocal = Inet6Address.getByAddress(null, InetAddress.getByName("fe80::1").address, 3) // On interface 3.
        val ours = sequenceOf(wifi, linkLocal)
        val resolved = InetAddress.getByName("fe80::1") // As mDNS gives it below Android 14: no interface.
        assertEquals(3, (AdbDiscovery.ownAddress(resolved, ours) as Inet6Address).scopeId)
        assertEquals(wifi, AdbDiscovery.ownAddress(InetAddress.getByName("192.168.1.20"), ours))
        assertNull(AdbDiscovery.ownAddress(InetAddress.getByName("192.168.1.30"), ours)) // Another phone.
    }
}
