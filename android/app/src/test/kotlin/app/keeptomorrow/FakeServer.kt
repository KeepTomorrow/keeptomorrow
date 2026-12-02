package app.keeptomorrow

import java.io.IOException
import java.io.InputStream
import java.net.InetAddress
import java.net.ServerSocket
import java.util.Collections
import kotlin.concurrent.thread

/** A tiny HTTP server on localhost. It keeps every request and answers it with [answer]: a status and a body. */
class FakeServer(private val answer: (Request) -> Pair<Int, String>) : AutoCloseable {
    class Request(val method: String, val path: String, val headers: List<String>, val body: String) {
        override fun toString() = "$method $path"
    }

    private val socket = ServerSocket(0, 50, InetAddress.getByName("127.0.0.1"))
    val url = "http://127.0.0.1:${socket.localPort}"
    val requests: MutableList<Request> = Collections.synchronizedList(mutableListOf())

    private val serving = thread {
        while (true) {
            val client = try {
                socket.accept()
            } catch (_: IOException) {
                break // Closed.
            }
            client.use {
                val input = it.getInputStream()
                val (method, path) = line(input).split(' ')
                val headers = generateSequence { line(input) }.takeWhile { line -> line.isNotEmpty() }.toList()
                val length = headers.firstOrNull { h -> h.startsWith("Content-Length:", ignoreCase = true) }
                    ?.substringAfter(':')?.trim()?.toInt() ?: 0
                val request = Request(method, path, headers, input.readNBytes(length).decodeToString())
                requests += request
                val (status, body) = answer(request)
                val bytes = body.toByteArray()
                it.getOutputStream().write(
                    "HTTP/1.1 $status X\r\nContent-Length: ${bytes.size}\r\nConnection: close\r\n\r\n".toByteArray() + bytes,
                )
            }
        }
    }

    /** What was asked, e.g. "POST /api/devices". */
    fun asked() = synchronized(requests) { requests.map { it.toString() } }

    override fun close() {
        socket.close()
        serving.join()
    }

    private fun line(input: InputStream) = generateSequence { input.read().takeIf { it >= 0 } }
        .takeWhile { it != '\n'.code }.map { it.toByte() }.toList().toByteArray().decodeToString().trimEnd('\r')
}
