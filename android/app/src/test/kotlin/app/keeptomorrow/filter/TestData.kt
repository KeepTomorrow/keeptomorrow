package app.keeptomorrow.filter

import java.io.ByteArrayOutputStream

val CLIENT_V4 = byteArrayOf(10, 111, 222.toByte(), 1)
val DNS_V4 = byteArrayOf(10, 111, 222.toByte(), 2)
val CLIENT_V6 = ByteArray(16) { if (it == 0) 0xfd.toByte() else if (it == 15) 1 else 0 }
val DNS_V6 = ByteArray(16) { if (it == 0) 0xfd.toByte() else if (it == 15) 2 else 0 }

/** A standard DNS query with "recursion desired" set. */
fun dnsQuery(name: String, type: Int = 1, id: Int = 0x1234): ByteArray {
    val out = ByteArrayOutputStream()
    out.write(byteArrayOf((id shr 8).toByte(), id.toByte(), 0x01, 0x00, 0, 1, 0, 0, 0, 0, 0, 0))
    for (label in name.split('.')) {
        out.write(label.length)
        out.write(label.toByteArray())
    }
    out.write(byteArrayOf(0, 0, type.toByte(), 0, 1))
    return out.toByteArray()
}

/** Sum of 16-bit words, for checking checksums. */
fun wordSum(vararg parts: ByteArray): Long {
    var s = 0L
    for (b in parts) {
        for (i in b.indices step 2) {
            val hi = (b[i].toLong() and 0xff) shl 8
            val lo = if (i + 1 < b.size) b[i + 1].toLong() and 0xff else 0
            s += hi or lo
        }
    }
    return s
}
