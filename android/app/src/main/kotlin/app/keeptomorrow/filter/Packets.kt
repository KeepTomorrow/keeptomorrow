package app.keeptomorrow.filter

/** A UDP datagram from the tunnel. Addresses are 4 bytes (IPv4) or 16 bytes (IPv6). */
class UdpPacket(
    val src: ByteArray,
    val dst: ByteArray,
    val srcPort: Int,
    val dstPort: Int,
    val payload: ByteArray,
)

/** Reads and builds the IPv4/IPv6 packets handled inside the tunnel. */
object Packets {
    private const val TCP = 6
    private const val UDP = 17
    private const val TCP_HEADER_LEN = 20
    private const val TCP_SYN_MASK = 0x17 // FIN (0x01), SYN (0x02), RST (0x04), ACK (0x10)
    private const val TCP_SYN = 0x02
    private const val TCP_RST_ACK = 0x14

    fun parseUdp(buf: ByteArray, len: Int): UdpPacket? {
        if (len < 1) return null
        return when (buf[0].toInt() ushr 4) {
            4 -> parseV4(buf, len)
            6 -> parseV6(buf, len)
            else -> null
        }
    }

    /**
     * Builds a TCP RST+ACK for an incoming TCP SYN to any port other than 53 (e.g. DoT :853,
     * DoH :443, or a blocked proxy), so apps fail fast and fall back to port 53 instead of hanging.
     * Returns null for TCP DNS (:53), non-SYN packets (preventing RST loops), or invalid packets.
     */
    fun tcpReset(buf: ByteArray, len: Int): ByteArray? {
        if (len < 40) return null
        val v6 = when (buf[0].toInt() ushr 4) {
            4 -> false
            6 -> true
            else -> return null
        }
        val at: Int
        val end: Int
        val src: ByteArray
        val dst: ByteArray
        if (v6) {
            if (len < 40 + TCP_HEADER_LEN || buf[6].toInt() != TCP) return null
            end = minOf(40 + buf.u16(4), len)
            at = 40
            src = buf.copyOfRange(8, 24)
            dst = buf.copyOfRange(24, 40)
        } else {
            val headerLen = (buf[0].toInt() and 0x0f) * 4
            if (headerLen < 20 || len < headerLen + TCP_HEADER_LEN || buf[9].toInt() != TCP) return null
            if (buf.u16(6) and 0x3fff != 0) return null
            end = minOf(buf.u16(2), len)
            at = headerLen
            src = buf.copyOfRange(12, 16)
            dst = buf.copyOfRange(16, 20)
        }
        if (at + TCP_HEADER_LEN > end) return null
        val srcPort = buf.u16(at)
        val dstPort = buf.u16(at + 2)
        if (dstPort == 53) return null
        val dataOffset = ((buf[at + 12].toInt() ushr 4) and 0x0f) * 4
        if (dataOffset < TCP_HEADER_LEN || at + dataOffset > end) return null
        val flags = buf[at + 13].toInt() and TCP_SYN_MASK
        if (flags != TCP_SYN) return null
        val ack = (buf.u32(at + 4) + 1L) and 0xffffffffL
        return buildTcpReset(dst, src, dstPort, srcPort, ack)
    }

    private fun buildTcpReset(src: ByteArray, dst: ByteArray, srcPort: Int, dstPort: Int, ack: Long): ByteArray {
        val v6 = src.size == 16
        val ipLen = if (v6) 40 else 20
        val out = ByteArray(ipLen + TCP_HEADER_LEN)
        if (v6) {
            out[0] = 0x60
            out.put16(4, TCP_HEADER_LEN)
            out[6] = TCP.toByte()
            out[7] = 64
            src.copyInto(out, 8)
            dst.copyInto(out, 24)
        } else {
            out[0] = 0x45
            out.put16(2, ipLen + TCP_HEADER_LEN)
            out.put16(6, 0x4000)
            out[8] = 64
            out[9] = TCP.toByte()
            src.copyInto(out, 12)
            dst.copyInto(out, 16)
            out.put16(10, checksum(out, 0, 20, 0))
        }
        out.put16(ipLen, srcPort)
        out.put16(ipLen + 2, dstPort)
        out.put32(ipLen + 8, ack)
        out[ipLen + 12] = 0x50 // 5 * 4 = 20-byte TCP header
        out[ipLen + 13] = TCP_RST_ACK.toByte()
        val pseudoHeader = sum(src, 0, src.size) + sum(dst, 0, dst.size) + TCP + TCP_HEADER_LEN
        out.put16(ipLen + 16, checksum(out, ipLen, TCP_HEADER_LEN, pseudoHeader))
        return out
    }

    private fun parseV4(b: ByteArray, len: Int): UdpPacket? {
        val headerLen = (b[0].toInt() and 0x0f) * 4
        if (headerLen < 20 || len < headerLen + 8 || b[9].toInt() != UDP) return null
        if (b.u16(6) and 0x3fff != 0) return null // Fragments; DNS queries aren't fragmented.
        val end = minOf(b.u16(2), len)
        return udp(b, headerLen, end, b.copyOfRange(12, 16), b.copyOfRange(16, 20))
    }

    private fun parseV6(b: ByteArray, len: Int): UdpPacket? {
        if (len < 48 || b[6].toInt() != UDP) return null
        val end = minOf(40 + b.u16(4), len)
        return udp(b, 40, end, b.copyOfRange(8, 24), b.copyOfRange(24, 40))
    }

    private fun udp(b: ByteArray, at: Int, end: Int, src: ByteArray, dst: ByteArray): UdpPacket? {
        val udpLen = b.u16(at + 4)
        if (udpLen < 8 || at + udpLen > end) return null
        return UdpPacket(src, dst, b.u16(at), b.u16(at + 2), b.copyOfRange(at + 8, at + udpLen))
    }

    /** The answer to [query]: same addresses and ports, swapped. */
    fun reply(query: UdpPacket, payload: ByteArray): ByteArray =
        build(query.dst, query.src, query.dstPort, query.srcPort, payload)

    fun build(src: ByteArray, dst: ByteArray, srcPort: Int, dstPort: Int, payload: ByteArray): ByteArray {
        val v6 = src.size == 16
        val ipLen = if (v6) 40 else 20
        val udpLen = 8 + payload.size
        val out = ByteArray(ipLen + udpLen)
        if (v6) {
            out[0] = 0x60
            out.put16(4, udpLen)
            out[6] = UDP.toByte()
            out[7] = 64 // Hop limit
            src.copyInto(out, 8)
            dst.copyInto(out, 24)
        } else {
            out[0] = 0x45
            out.put16(2, ipLen + udpLen)
            out.put16(6, 0x4000) // Don't fragment
            out[8] = 64 // TTL
            out[9] = UDP.toByte()
            src.copyInto(out, 12)
            dst.copyInto(out, 16)
            out.put16(10, checksum(out, 0, 20, 0))
        }
        out.put16(ipLen, srcPort)
        out.put16(ipLen + 2, dstPort)
        out.put16(ipLen + 4, udpLen)
        payload.copyInto(out, ipLen + 8)
        val pseudoHeader = sum(src, 0, src.size) + sum(dst, 0, dst.size) + UDP + udpLen
        val udpChecksum = checksum(out, ipLen, udpLen, pseudoHeader)
        out.put16(ipLen + 6, if (udpChecksum == 0) 0xffff else udpChecksum)
        return out
    }

    /** Internet checksum: ones' complement of the ones' complement sum. */
    internal fun checksum(b: ByteArray, at: Int, len: Int, initial: Long): Int {
        var s = initial + sum(b, at, len)
        while (s ushr 16 != 0L) s = (s and 0xffff) + (s ushr 16)
        return (s.inv() and 0xffff).toInt()
    }

    private fun sum(b: ByteArray, at: Int, len: Int): Long {
        var s = 0L
        var i = at
        while (i + 1 < at + len) {
            s += b.u16(i)
            i += 2
        }
        if (i < at + len) s += (b[i].toLong() and 0xff) shl 8
        return s
    }
}
