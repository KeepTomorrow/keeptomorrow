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

    @Test
    fun tcpResetAnswersNonDnsIpv4SynWithValidChecksums() {
        val syn = tcpSynV4(CLIENT_V4, DNS_V4, 54321, 853, 0xffffffffL)
        val rst = Packets.tcpReset(syn, syn.size)!!
        assertEquals(40, rst.size)
        assertEquals(6, rst[9].toInt())
        assertArrayEquals(DNS_V4, rst.copyOfRange(12, 16))
        assertArrayEquals(CLIENT_V4, rst.copyOfRange(16, 20))
        assertEquals(853, rst.u16(20))
        assertEquals(54321, rst.u16(22))
        assertEquals(0L, rst.u32(24))
        assertEquals(0L, rst.u32(28)) // 0xffffffff + 1 wraps to 0
        assertEquals(0x14, rst[33].toInt() and 0xff) // RST | ACK
        assertEquals(0, Packets.checksum(rst, 0, 20, 0))
        assertTcpChecksumValid(rst, 20, DNS_V4, CLIENT_V4)
    }

    @Test
    fun tcpResetAnswersNonDnsIpv6SynWithValidChecksum() {
        val syn = tcpSynV6(CLIENT_V6, DNS_V6, 54321, 443, 100L)
        val rst = Packets.tcpReset(syn, syn.size)!!
        assertEquals(60, rst.size)
        assertEquals(6, rst[6].toInt())
        assertArrayEquals(DNS_V6, rst.copyOfRange(8, 24))
        assertArrayEquals(CLIENT_V6, rst.copyOfRange(24, 40))
        assertEquals(443, rst.u16(40))
        assertEquals(54321, rst.u16(42))
        assertEquals(101L, rst.u32(48))
        assertEquals(0x14, rst[53].toInt() and 0xff)
        assertTcpChecksumValid(rst, 40, DNS_V6, CLIENT_V6)
    }

    @Test
    fun tcpResetSkipsPort53AndNonSynPackets() {
        val dnsSyn = tcpSynV4(CLIENT_V4, DNS_V4, 54321, 53, 42L)
        assertNull(Packets.tcpReset(dnsSyn, dnsSyn.size))
        val ack = tcpSynV4(CLIENT_V4, DNS_V4, 54321, 443, 42L, flags = 0x10)
        assertNull(Packets.tcpReset(ack, ack.size))
        val synAck = tcpSynV4(CLIENT_V4, DNS_V4, 54321, 443, 42L, flags = 0x12)
        assertNull(Packets.tcpReset(synAck, synAck.size))
        val rst = tcpSynV4(CLIENT_V4, DNS_V4, 54321, 443, 42L, flags = 0x04)
        assertNull(Packets.tcpReset(rst, rst.size))
    }

    private fun tcpSynV4(src: ByteArray, dst: ByteArray, srcPort: Int, dstPort: Int, seq: Long, flags: Int = 0x02): ByteArray {
        val out = ByteArray(40)
        out[0] = 0x45
        out.put16(2, 40)
        out[8] = 64
        out[9] = 6
        src.copyInto(out, 12)
        dst.copyInto(out, 16)
        out.put16(20, srcPort)
        out.put16(22, dstPort)
        out.put32(24, seq)
        out[32] = 0x50
        out[33] = flags.toByte()
        return out
    }

    private fun tcpSynV6(src: ByteArray, dst: ByteArray, srcPort: Int, dstPort: Int, seq: Long, flags: Int = 0x02): ByteArray {
        val out = ByteArray(60)
        out[0] = 0x60
        out.put16(4, 20)
        out[6] = 6
        out[7] = 64
        src.copyInto(out, 8)
        dst.copyInto(out, 24)
        out.put16(40, srcPort)
        out.put16(42, dstPort)
        out.put32(44, seq)
        out[52] = 0x50
        out[53] = flags.toByte()
        return out
    }

    private fun assertUdpChecksumValid(packet: ByteArray, at: Int, src: ByteArray, dst: ByteArray) {
        val segment = packet.copyOfRange(at, packet.size)
        val pseudoHeader = wordSum(src, dst) + 17 + segment.size
        assertEquals(0, Packets.checksum(segment, 0, segment.size, pseudoHeader))
    }

    private fun assertTcpChecksumValid(packet: ByteArray, at: Int, src: ByteArray, dst: ByteArray) {
        val segment = packet.copyOfRange(at, packet.size)
        val pseudoHeader = wordSum(src, dst) + 6 + segment.size
        assertEquals(0, Packets.checksum(segment, 0, segment.size, pseudoHeader))
    }
}
