package app.keeptomorrow.filter

import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class DnsTest {

    @Test
    fun readsTheName() {
        val q = Dns.parseQuestion(dnsQuery("WWW.Example.com", type = 28))!!
        assertEquals("www.example.com", q.name)
    }

    @Test
    fun nxdomainAnswersTheSameQuestion() {
        val query = dnsQuery("example.com", id = 0xbeef)
        val reply = Dns.nxdomain(query, Dns.parseQuestion(query)!!)
        assertEquals(0xbeef, reply.u16(0))
        assertEquals(0x8183, reply.u16(2)) // Response, recursion desired + available, NXDOMAIN
        assertEquals(1, reply.u16(4))
        assertEquals(0, reply.u16(6))
        assertArrayEquals(query.copyOfRange(12, query.size), reply.copyOfRange(12, reply.size))
    }

    @Test
    fun capsCacheTimes() {
        val answer = response(ttl = 3600, rdata = byteArrayOf(93, 184.toByte(), 216.toByte(), 34))
        val query = dnsQuery("example.com")
        val capped = Dns.upstreamAnswer(query, answer)!!
        val ttlAt = answer.size - 4 - 2 - 4 // Before rdlength and the 4-byte address
        assertEquals(60L, capped.u32(ttlAt))
        assertEquals(30L, Dns.upstreamAnswer(query, response(ttl = 30, rdata = ByteArray(4)))!!.u32(ttlAt))
    }

    @Test
    fun dropsUnreadableAnswers() {
        val answer = response(ttl = 3600, rdata = ByteArray(4))
        val cut = answer.copyOf(answer.size - 3)
        assertNull(Dns.upstreamAnswer(dnsQuery("example.com"), cut))
        assertNull(Dns.upstreamAnswer(dnsQuery("example.com"), ByteArray(5)))
    }

    @Test
    fun ignoresResponsesAndMalformedQueries() {
        val response = dnsQuery("example.com").also { it.put16(2, 0x8180) }
        assertNull(Dns.parseQuestion(response))
        val pointer = dnsQuery("example.com").also { it[12] = 0xc0.toByte() }
        assertNull(Dns.parseQuestion(pointer))
        val query = dnsQuery("example.com")
        assertNull(Dns.parseQuestion(query.copyOf(query.size - 2)))
        assertNull(Dns.parseQuestion(ByteArray(5)))
    }

    /** A response with one A record whose name points back to the question. */
    private fun response(ttl: Long, rdata: ByteArray): ByteArray {
        val query = dnsQuery("example.com")
        val record = ByteArray(12 + rdata.size)
        record.put16(0, 0xc00c) // Pointer to the question's name
        record.put16(2, 1) // A
        record.put16(4, 1) // IN
        record.put32(6, ttl)
        record.put16(10, rdata.size)
        rdata.copyInto(record, 12)
        return (query + record).also {
            it.put16(2, 0x8180)
            it.put16(6, 1)
        }
    }
}
