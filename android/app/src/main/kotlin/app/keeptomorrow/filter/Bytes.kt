package app.keeptomorrow.filter

/** Big-endian reads and writes, as used by IP, UDP and DNS headers. */
internal fun ByteArray.u16(at: Int): Int =
    ((this[at].toInt() and 0xff) shl 8) or (this[at + 1].toInt() and 0xff)

internal fun ByteArray.put16(at: Int, value: Int) {
    this[at] = (value ushr 8).toByte()
    this[at + 1] = value.toByte()
}

internal fun ByteArray.u32(at: Int): Long = (u16(at).toLong() shl 16) or u16(at + 2).toLong()

internal fun ByteArray.put32(at: Int, value: Long) {
    put16(at, (value ushr 16).toInt())
    put16(at + 2, value.toInt())
}
