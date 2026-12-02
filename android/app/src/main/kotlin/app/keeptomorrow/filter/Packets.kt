package app.keeptomorrow.filter

/** A UDP datagram from the tunnel. Addresses are 4 bytes (IPv4) or 16 bytes (IPv6). */
class UdpPacket(
    val src: ByteArray,
    val dst: ByteArray,
    val srcPort: Int,
    val dstPort: Int,
    val payload: ByteArray,
)

/** Reads and builds the IPv4/IPv6 UDP packets that carry DNS through the tunnel. */
object Packets {
    private const val UDP = 17

    fun parseUdp(buf: ByteArray, len: Int): UdpPacket? {
        if (len < 1) return null
        return when (buf[0].toInt() ushr 4) {
            4 -> parseV4(buf, len)
            6 -> parseV6(buf, len)
            else -> null
        }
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
