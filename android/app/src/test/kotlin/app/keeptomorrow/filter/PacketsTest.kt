package app.keeptomorrow.filter

import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Test

class PacketsTest {

    private val payload = byteArrayOf(1, 2, 3, 4, 5) // Odd length checks checksum padding.

    @Test
    fun ipv4RoundTripWithValidChecksums() {
        val packet = Packets.build(CLIENT_V4, DNS_V4, 40000, 53, payload)
        val udp = Packets.parseUdp(packet, packet.size)!!
        assertArrayEquals(CLIENT_V4, udp.src)
        assertArrayEquals(DNS_V4, udp.dst)
        assertEquals(40000, udp.srcPort)
        assertEquals(53, udp.dstPort)
        assertArrayEquals(payload, udp.payload)
        assertEquals(0, Packets.checksum(packet, 0, 20, 0))
        assertUdpChecksumValid(packet, 20, CLIENT_V4, DNS_V4)
    }

    @Test
    fun ipv6RoundTripWithValidChecksum() {
        val packet = Packets.build(CLIENT_V6, DNS_V6, 40000, 53, payload)
        val udp = Packets.parseUdp(packet, packet.size)!!
        assertArrayEquals(CLIENT_V6, udp.src)
        assertArrayEquals(DNS_V6, udp.dst)
        assertArrayEquals(payload, udp.payload)
        assertUdpChecksumValid(packet, 40, CLIENT_V6, DNS_V6)
    }

    @Test
    fun replySwapsAddressesAndPorts() {
        val query = Packets.parseUdp(Packets.build(CLIENT_V4, DNS_V4, 40000, 53, payload), 33)!!
        val reply = Packets.reply(query, payload)
        val udp = Packets.parseUdp(reply, reply.size)!!
        assertArrayEquals(DNS_V4, udp.src)
        assertArrayEquals(CLIENT_V4, udp.dst)
        assertEquals(53, udp.srcPort)
        assertEquals(40000, udp.dstPort)
    }

    @Test
    fun ignoresNonUdpAndBrokenPackets() {
        val tcp = Packets.build(CLIENT_V4, DNS_V4, 40000, 53, payload).also { it[9] = 6 }
        assertNull(Packets.parseUdp(tcp, tcp.size))
        assertNull(Packets.parseUdp(ByteArray(10), 10))
        assertNull(Packets.parseUdp(byteArrayOf(0x70), 1))
        val packet = Packets.build(CLIENT_V4, DNS_V4, 40000, 53, payload)
        assertNull(Packets.parseUdp(packet, packet.size - 3)) // Cut short
        assertNotNull(Packets.parseUdp(packet, packet.size))
    }

    private fun assertUdpChecksumValid(packet: ByteArray, at: Int, src: ByteArray, dst: ByteArray) {
        val segment = packet.copyOfRange(at, packet.size)
        val pseudoHeader = wordSum(src, dst) + 17 + segment.size
        assertEquals(0, Packets.checksum(segment, 0, segment.size, pseudoHeader))
    }
}
