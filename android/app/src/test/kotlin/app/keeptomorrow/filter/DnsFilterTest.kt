package app.keeptomorrow.filter

import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertSame
import org.junit.Assert.assertTrue
import org.junit.Test

class DnsFilterTest {

    private val filter = DnsFilter(Blocklist.Builder().add(sequenceOf("csgoroll.com")).build())

    private fun query(name: String, port: Int = 53, v6: Boolean = false): ByteArray =
        if (v6) Packets.build(CLIENT_V6, DNS_V6, 5555, port, dnsQuery(name))
        else Packets.build(CLIENT_V4, DNS_V4, 5555, port, dnsQuery(name))

    @Test
    fun answersBlockedNamesWithNxdomain() {
        for (v6 in listOf(false, true)) {
            val packet = query("www.csgoroll.com", v6 = v6)
            val result = filter.handle(packet, packet.size)
            assertTrue(result is DnsFilter.Result.Reply)
            val reply = (result as DnsFilter.Result.Reply).packet
            val udp = Packets.parseUdp(reply, reply.size)!!
            assertArrayEquals(if (v6) DNS_V6 else DNS_V4, udp.src)
            assertEquals(53, udp.srcPort)
            assertEquals(5555, udp.dstPort)
            assertEquals(3, udp.payload.u16(2) and 0x0f)
        }
    }

    @Test
    fun forwardsEverythingElse() {
        val packet = query("example.com")
        val result = filter.handle(packet, packet.size)
        assertTrue(result is DnsFilter.Result.Forward)
        assertArrayEquals(dnsQuery("example.com"), (result as DnsFilter.Result.Forward).query.payload)
    }

    @Test
    fun turnsOffFirefoxDnsOverHttps() {
        val packet = query("use-application-dns.net")
        assertTrue(filter.handle(packet, packet.size) is DnsFilter.Result.Reply)
    }

    @Test
    fun dropsNonDnsTraffic() {
        val packet = query("example.com", port = 443)
        assertSame(DnsFilter.Result.Drop, filter.handle(packet, packet.size))
    }

    @Test
    fun resetsBlockedTcpSynAndLeavesTcpDnsAlone() {
        val dotSyn = ByteArray(40).apply {
            this[0] = 0x45
            put16(2, 40)
            this[8] = 64
            this[9] = 6
            CLIENT_V4.copyInto(this, 12)
            DNS_V4.copyInto(this, 16)
            put16(20, 50000)
            put16(22, 853)
            this[32] = 0x50
            this[33] = 0x02
        }
        val result = filter.handle(dotSyn, dotSyn.size)
        assertTrue(result is DnsFilter.Result.Reply)
        assertEquals(0x14, (result as DnsFilter.Result.Reply).packet[33].toInt() and 0xff)

        dotSyn.put16(22, 53) // TCP DNS stays for TcpDnsEndpoint.
        assertSame(DnsFilter.Result.Drop, filter.handle(dotSyn, dotSyn.size))
    }

    @Test
    fun bothTransportsApplyTheCurrentListCanaryAndProxyRules() {
        var hosts = setOf("proxy.test")
        val shared = DnsFilter(Blocklist.Builder().add(sequenceOf("blocked.test")).build()) { hosts }
        for (name in listOf("child.blocked.test", "use-application-dns.net", "proxy.test")) {
            val tcp = shared.decide(dnsQuery(name)) as DnsFilter.Decision.Reply
            val packet = query(name)
            val udp = (shared.handle(packet, packet.size) as DnsFilter.Result.Reply).packet
            assertArrayEquals(tcp.payload, Packets.parseUdp(udp, udp.size)!!.payload)
        }
        hosts = emptySet()
        assertSame(DnsFilter.Decision.Forward, shared.decide(dnsQuery("proxy.test")))
        assertSame(DnsFilter.Decision.Drop, shared.decide(byteArrayOf(0, 1)))
    }
}
