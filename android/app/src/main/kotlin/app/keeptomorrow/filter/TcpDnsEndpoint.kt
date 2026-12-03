package app.keeptomorrow.filter

import java.security.SecureRandom

/** One tunnel worker owns this endpoint and its callbacks. */
internal class TcpDnsEndpoint(
    destinations: Array<String>,
    private val emitPacket: (ByteArray) -> Unit,
    private val emitQuery: (Long, ByteArray) -> Unit,
) : AutoCloseable {
    private var handle = nativeOpen(destinations.joinToString("\n"), SecureRandom().nextLong()).also {
        require(it != 0L) { "Invalid DNS destinations" }
    }
    private val token = LongArray(1)

    fun tick(packet: ByteArray?, length: Int, nowMillis: Long): Int {
        val delay = nativeTick(handle, packet, length, nowMillis)
        while (true) {
            val bytes = nativeEvent(handle, token) ?: break
            if (token[0] == 0L) emitPacket(bytes) else emitQuery(token[0], bytes)
        }
        return delay
    }

    fun answer(token: Long, payload: ByteArray?) = nativeAnswer(handle, token, payload)

    override fun close() {
        nativeClose(handle)
        handle = 0
    }

    private external fun nativeOpen(addresses: String, seed: Long): Long
    private external fun nativeTick(handle: Long, packet: ByteArray?, length: Int, now: Long): Int
    private external fun nativeEvent(handle: Long, token: LongArray): ByteArray?
    private external fun nativeAnswer(handle: Long, token: Long, payload: ByteArray?)
    private external fun nativeClose(handle: Long)

    companion object {
        init { System.loadLibrary("ktdns") }
    }
}
