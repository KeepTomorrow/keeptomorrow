package app.keeptomorrow.filter

/** Just enough DNS to read a query's name, answer "no such domain" and shorten cache times. */
object Dns {
    private const val OPT = 41
    class Question(val name: String, val end: Int)

    /** Reads the single question of a standard query. Returns null for anything else. */
    fun parseQuestion(msg: ByteArray): Question? {
        if (msg.size < 12) return null
        val isResponse = msg.u16(2) and 0x8000 != 0
        if (isResponse || msg.u16(4) != 1) return null
        val name = StringBuilder()
        var i = 12
        while (true) {
            if (i >= msg.size) return null
            val len = msg[i].toInt() and 0xff
            if (len == 0) break
            if (len > 63 || i + 1 + len > msg.size) return null // Also rejects compression pointers.
            if (name.isNotEmpty()) name.append('.')
            for (k in i + 1..i + len) name.append((msg[k].toInt() and 0xff).toChar())
            i += 1 + len
        }
        val end = i + 5 // Root label, type, class
        if (end > msg.size) return null
        return Question(name.toString().lowercase(), end)
    }

    /**
     * Lowers every TTL in [answer] to at most [max] seconds, so phones don't keep using a cached
     * answer long after a list update or a newly switched-on category. Unchanged if unreadable.
     */
    fun capTtls(answer: ByteArray, max: Long): ByteArray {
        if (answer.size < 12) return answer
        val out = answer.copyOf()
        var i = 12
        repeat(out.u16(4)) {
            i = skipName(out, i) + 4 // Type and class
            if (i < 4) return answer
        }
        repeat(out.u16(6) + out.u16(8) + out.u16(10)) {
            i = skipName(out, i)
            if (i < 0 || i + 10 > out.size) return answer
            if (out.u16(i) != OPT && out.u32(i + 4) > max) out.put32(i + 4, max) // OPT keeps flags in the TTL field.
            i += 10 + out.u16(i + 8)
        }
        return if (i <= out.size) out else answer
    }

    /** The position after the name at [at], or -1 if it's malformed. A pointer ends a name. */
    private fun skipName(msg: ByteArray, at: Int): Int {
        var i = at
        while (i < msg.size) {
            val len = msg[i].toInt() and 0xff
            when {
                len == 0 -> return i + 1
                len and 0xc0 == 0xc0 -> return if (i + 2 <= msg.size) i + 2 else -1
                len and 0xc0 != 0 -> return -1
                else -> i += 1 + len
            }
        }
        return -1
    }

    /** An NXDOMAIN answer to [query], repeating its question. */
    fun nxdomain(query: ByteArray, question: Question): ByteArray {
        val out = query.copyOf(question.end)
        val keep = query.u16(2) and 0x7900 // Opcode and "recursion desired"
        out.put16(2, 0x8000 or keep or 0x0080 or 3) // Response, recursion available, NXDOMAIN
        out.put16(6, 0)
        out.put16(8, 0)
        out.put16(10, 0)
        return out
    }
}
