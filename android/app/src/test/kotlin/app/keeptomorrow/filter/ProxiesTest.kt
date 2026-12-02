package app.keeptomorrow.filter

import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.net.InetAddress

class ProxiesTest {

    private fun routable(ip: String) = Proxies.routable(InetAddress.getByName(ip))

    @Test
    fun skipsProxiesOnThePhoneItself() {
        // Android refuses a VPN route to loopback, and a manual proxy can be "localhost".
        for (ip in listOf("127.0.0.1", "127.8.8.8", "::1", "0.0.0.0", "::")) assertFalse(ip, routable(ip))
    }

    @Test
    fun routesEveryOtherProxy() {
        // Link-local too: a router the user controls can answer on one.
        for (ip in listOf("192.0.2.1", "10.0.0.8", "192.168.1.1", "169.254.1.1", "2001:db8::1", "fe80::1")) {
            assertTrue(ip, routable(ip))
        }
    }
}
