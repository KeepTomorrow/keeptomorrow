package app.keeptomorrow.filter

import app.keeptomorrow.lock.BypassApps
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File
import java.net.InetAddress

class ExcludedAppsTest {

    @Test
    fun allExcludedAppsAreDeclaredInManifestQueries() {
        val manifest = File("src/main/AndroidManifest.xml").readText()
        val queried = Regex("""<package\s+android:name="([^"]+)"""")
            .findAll(manifest).map { it.groupValues[1] }.toSet()
        val all = PhoneServices.PACKAGES + BankingApps.PACKAGES
        assertEquals("Duplicate excluded package", all.size, all.toSet().size)
        for (pkg in all) {
            assertTrue("Missing <queries><package> for $pkg", pkg in queried)
            assertTrue("Invalid package format: $pkg", Blocklist.normalize(pkg) != null)
        }
    }

    @Test
    fun excludedAppsNeverIncludeBrowsersBypassOrGamblingApps() {
        val excluded = (PhoneServices.PACKAGES + BankingApps.PACKAGES).toSet()
        val forbidden = BypassApps.PACKAGES.toSet() + setOf(
            "com.android.chrome", "com.chrome.beta", "org.mozilla.firefox", "com.brave.browser",
            "com.microsoft.emmx", "com.sec.android.app.sbrowser", "com.duckduckgo.mobile.android",
            "com.vivaldi.browser", "com.kiwibrowser.browser",
        )
        for (pkg in forbidden) assertFalse("Must not exclude $pkg", pkg in excluded)

        val gamblingFile = File("src/main/assets/${GamblingApps.LIST}")
        if (gamblingFile.exists()) {
            val gambling = Blocklist.Builder().addFile(gamblingFile.name, gamblingFile.inputStream()).build()
            for (pkg in excluded) assertFalse("Overlaps gambling app list: $pkg", gambling.hasExactly(pkg))
        }
    }

    @Test
    fun ranksValidatedCellularAheadOfDeadWifi() {
        val wifiDns = InetAddress.getByName("192.168.1.1")
        val cellDns = InetAddress.getByName("10.0.0.1")
        val ranked = FilterVpnService.rankUpstreamServers(
            listOf(
                FilterVpnService.NetworkDns("wifi", validated = false, cellular = false, dnsServers = listOf(wifiDns)),
                FilterVpnService.NetworkDns("cell", validated = true, cellular = true, dnsServers = listOf(cellDns)),
            ),
        )
        assertEquals("cell" to cellDns, ranked[0])
        assertEquals("wifi" to wifiDns, ranked[1])
        assertEquals("cell", ranked[2].first) // Fallbacks bind to the validated primary network.
    }

    @Test
    fun prefersIpv6FallbacksOnIpv6OnlyPrimaryNetwork() {
        val v6Dns = InetAddress.getByName("2001:4860:4860::8888")
        val ranked = FilterVpnService.rankUpstreamServers(
            listOf(FilterVpnService.NetworkDns("cell", validated = true, cellular = true, dnsServers = listOf(v6Dns))),
        )
        assertEquals("cell" to v6Dns, ranked[0])
        assertEquals(InetAddress.getByName("2620:fe::fe"), ranked[1].second)
        assertEquals(InetAddress.getByName("2606:4700:4700::1111"), ranked[2].second)
        assertEquals(InetAddress.getByName("9.9.9.9"), ranked[3].second)
    }

    @Test
    fun keepsUnvalidatedWifiForCaptivePortalsWhenAlone() {
        val portalDns = InetAddress.getByName("192.168.50.1")
        val ranked = FilterVpnService.rankUpstreamServers(
            listOf(FilterVpnService.NetworkDns("wifi", validated = false, cellular = false, dnsServers = listOf(portalDns))),
        )
        assertEquals("wifi" to portalDns, ranked[0])
        assertEquals(InetAddress.getByName("9.9.9.9"), ranked[1].second)
    }
}
