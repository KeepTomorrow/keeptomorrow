package app.keeptomorrow.filter

import org.junit.Assert.*
import org.junit.After
import org.junit.Test
import java.io.DataInputStream
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.ServerSocket
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit

class TcpDnsUpstreamTest {
    private val query = dnsQuery("allowed.test", type = 16)
    private val workers = TcpDnsUpstream.newWorkerPool()

    @After fun stopWorkers() { workers.shutdownNow() }

    private fun server() = ServerSocket(0, 4, InetAddress.getLoopbackAddress()).apply { soTimeout = 15_000 }
    private fun resolver(server: ServerSocket) = TcpResolver(InetSocketAddress(server.inetAddress, server.localPort))

    private fun result(upstream: TcpDnsUpstream): ByteArray? {
        val until = System.nanoTime() + TimeUnit.SECONDS.toNanos(15)
        while (System.nanoTime() < until) {
            var done = false
            var reply: ByteArray? = null
            upstream.collect { token, answer -> assertEquals(7L, token); done = true; reply = answer }
            if (done) return reply
            Thread.sleep(5)
        }
        throw AssertionError("Missing DNS completion")
    }

    private fun largeAnswer(): ByteArray {
        // Eight 200-byte TXT strings in one answer.
        val record = ByteArray(12 + 8 * 201)
        record.put16(0, 0xc00c)
        record.put16(2, 16)
        record.put16(4, 1)
        record.put32(6, 750)
        record.put16(10, record.size - 12)
        for (i in 12 until record.size step 201) record[i] = 200.toByte()
        return (query + record).apply { put16(2, 0x8180); put16(6, 1) }
    }

    @Test fun splitTcpFrameCarriesFullAnswerAndCapsCacheTime() {
        val answer = largeAnswer()
        server().use { listener ->
            TcpDnsUpstream(workers, { listOf(resolver(listener)) }).use { upstream ->
                assertTrue(upstream.submit(7, query))
                listener.accept().use { peer ->
                    peer.soTimeout = 2000
                    val input = DataInputStream(peer.getInputStream())
                    val sent = ByteArray(input.readUnsignedShort())
                    input.readFully(sent)
                    assertArrayEquals(query, sent)
                    peer.getOutputStream().apply {
                        write(answer.size ushr 8)
                        Thread.sleep(10)
                        write(answer.size and 0xff)
                        write(answer, 0, 32)
                        Thread.sleep(10)
                        write(answer, 32, answer.size - 32)
                    }
                    val wanted = answer.copyOf().apply { put32(query.size + 6, 60) }
                    assertArrayEquals(wanted, result(upstream))
                }
            }
        }
    }

    @Test fun oversizedUdpAnswersFitTheTunnelAndRequestTcpRetry() {
        for (headerSize in listOf(28, 48)) {
            val limit = 1500 - headerSize
            val reply = Dns.upstreamAnswer(query, largeAnswer().copyOf(limit + 1), limit)!!
            assertEquals(0x0200, reply.u16(2) and 0x0200)
            assertEquals(0, reply.u16(6))
            assertEquals(query.size, reply.size)
            assertArrayEquals(query.copyOfRange(12, query.size), reply.copyOfRange(12, reply.size))
            assertNull(Dns.upstreamAnswer(query, reply))
        }
    }

    @Test fun rejectsWrongIdQuestionTypeFlagsAndIncompleteRecords() {
        val answer = largeAnswer()
        for (change in listOf<(ByteArray) -> Unit>(
            { it.put16(0, 1) }, { it[13] = 'z'.code.toByte() }, { it.put16(query.size - 4, 28) },
            { it.put16(2, 0x0180) }, { it.put16(2, 0xa980) }, { it.put16(6, 4) },
        )) assertNull(Dns.upstreamAnswer(query, answer.copyOf().also(change)))
        assertNull(Dns.upstreamAnswer(query, answer.copyOf(answer.size - 1)))
    }

    @Test fun stalledResolverTimesOut() {
        server().use { listener ->
            TcpDnsUpstream(workers, { listOf(resolver(listener)) }, timeoutMs = 500).use { upstream ->
                assertTrue(upstream.submit(7, query))
                assertNull(result(upstream))
                assertFalse(upstream.pending)
            }
        }
    }

    @Test fun closingAGenerationReleasesAnOpenSocket() {
        server().use { listener ->
            TcpDnsUpstream(workers, { listOf(resolver(listener)) }, timeoutMs = 30_000).use { upstream ->
                assertTrue(upstream.submit(7, query))
                listener.accept().use { peer ->
                    peer.soTimeout = 10_000
                    val input = DataInputStream(peer.getInputStream())
                    input.readFully(ByteArray(input.readUnsignedShort()))
                    upstream.close()
                    assertEquals(-1, input.read())
                    assertFalse(upstream.pending)
                }
            }
        }
    }

    @Test fun networkChangesCancelQueuedRequestsAndShareTheWorkerLimit() {
        val gate = CountDownLatch(1)
        try {
            repeat(3) {
                TcpDnsUpstream(workers, { gate.await(); emptyList() }).use { upstream ->
                    for (token in 1L..16L) assertTrue(upstream.submit(token, query))
                    assertFalse(upstream.submit(17L, query))
                }
                assertTrue(workers.queue.isEmpty())
                assertTrue(workers.largestPoolSize <= 4)
            }
        } finally {
            gate.countDown()
        }
    }
}
