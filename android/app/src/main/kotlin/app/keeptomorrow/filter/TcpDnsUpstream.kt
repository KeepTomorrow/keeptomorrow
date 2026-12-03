package app.keeptomorrow.filter

import java.io.DataInputStream
import java.io.DataOutputStream
import java.io.IOException
import java.net.InetSocketAddress
import java.net.Socket
import java.util.concurrent.ArrayBlockingQueue
import java.util.concurrent.Future
import java.util.concurrent.RejectedExecutionException
import java.util.concurrent.ThreadPoolExecutor
import java.util.concurrent.TimeUnit

internal class TcpResolver(val address: InetSocketAddress, val bind: (Socket) -> Unit = {})

/** One tunnel generation's DNS exchanges. Only its TUN thread submits and collects answers. */
internal class TcpDnsUpstream(
    private val workers: ThreadPoolExecutor,
    private val servers: () -> List<TcpResolver>,
    private val timeoutMs: Int = 2000,
) : AutoCloseable {
    private val calls = mutableMapOf<Long, Call>()
    val pending get() = calls.isNotEmpty()

    private class Call(val deadline: Long) : AutoCloseable {
        lateinit var result: Future<ByteArray?>
        private var closed = false
        private var socket: Socket? = null

        @Synchronized fun open(): Socket? = if (closed) null else Socket().also { socket = it }

        @Synchronized override fun close() {
            closed = true
            runCatching { socket?.close() }
            result.cancel(true)
        }
    }

    fun submit(token: Long, query: ByteArray): Boolean {
        if (calls.size >= 16) return false
        val call = Call(System.nanoTime() + TimeUnit.MILLISECONDS.toNanos(2L * timeoutMs))
        try {
            call.result = workers.submit<ByteArray?> { resolve(call, query) }
        } catch (_: RejectedExecutionException) {
            return false
        }
        calls[token] = call
        return true
    }

    private fun resolve(call: Call, query: ByteArray): ByteArray? {
        for (server in servers()) {
            if (System.nanoTime() >= call.deadline) break
            try {
                val socket = call.open() ?: break
                socket.use {
                    it.soTimeout = timeoutMs
                    server.bind(it)
                    it.connect(server.address, timeoutMs)
                    val output = DataOutputStream(it.getOutputStream())
                    output.writeShort(query.size)
                    output.write(query)
                    val input = DataInputStream(it.getInputStream())
                    val answer = ByteArray(input.readUnsignedShort())
                    input.readFully(answer)
                    if (System.nanoTime() < call.deadline) Dns.upstreamAnswer(query, answer)?.let { reply -> return reply }
                }
            } catch (_: IOException) {
                // The next resolver can still answer within the deadline.
            }
        }
        return null
    }

    fun collect(answer: (Long, ByteArray?) -> Unit) {
        val iterator = calls.iterator()
        while (iterator.hasNext()) {
            val (token, call) = iterator.next()
            if (!call.result.isDone && System.nanoTime() < call.deadline) continue
            val reply = if (call.result.isDone) runCatching { call.result.get() }.getOrNull() else null
            call.close()
            iterator.remove()
            answer(token, reply)
        }
    }

    override fun close() {
        calls.values.forEach { it.close() }
        calls.clear()
        workers.purge()
    }

    companion object {
        fun newWorkerPool() = ThreadPoolExecutor(4, 4, 0, TimeUnit.SECONDS, ArrayBlockingQueue(16))
    }
}
