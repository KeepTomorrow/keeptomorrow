package app.keeptomorrow.filter

/** Just enough DNS to read a query's name, answer "no such domain" and shorten cache times. */
object Dns {
    private const val OPT = 41
    class Question(val name: String, val end: Int)

    /** Reads the single question of a standard query. Returns null for anything else. */
    fun parseQuestion(msg: ByteArray): Question? {
        if (msg.size < 12 || msg.u16(2) and 0xf800 != 0) return null
        val question = readQuestion(msg) ?: return null
        return question.takeIf { records(msg, it.end) {} }
    }

    private fun readQuestion(msg: ByteArray): Question? {
        if (msg.u16(4) != 1) return null
        val name = StringBuilder()
        var i = 12
        while (true) {
            if (i >= msg.size || i - 12 >= 255) return null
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

    /** Accept only an answer to our question. An oversized UDP reply asks the client to retry over TCP. */
    fun upstreamAnswer(query: ByteArray, answer: ByteArray, udpLimit: Int? = null): ByteArray? {
        val asked = parseQuestion(query) ?: return null
        if (answer.size < 12 || answer.u16(2) and 0xf800 != 0x8000 || answer.u16(0) != query.u16(0)) return null
        val echoed = readQuestion(answer) ?: return null
        if (asked.end != echoed.end || query.u32(asked.end - 4) != answer.u32(echoed.end - 4)) return null
        if ((12 until asked.end - 4).any { query[it].foldAscii() != answer[it].foldAscii() }) return null
        val truncated = answer.u16(2) and 0x0200 != 0
        if (truncated || (udpLimit != null && answer.size > udpLimit)) {
            if (udpLimit == null) return null
            return query.copyOf(asked.end).also {
                it.put16(2, (answer.u16(2) or 0x0200) and 0xffdf) // Truncated question only, never authenticated.
                it.fill(0, 6, 12)
            }
        }
        val out = answer.copyOf()
        val valid = records(out, echoed.end) { i ->
            // OPT carries flags here. Other records expire within a minute of a list change.
            if (out.u16(i) != OPT && out.u32(i + 4) > 60L) out.put32(i + 4, 60L)
        }
        return if (valid) out else null
    }

    private fun Byte.foldAscii(): Int = if (toInt() in 65..90) toInt() + 32 else toInt()

    private inline fun records(msg: ByteArray, start: Int, visit: (Int) -> Unit): Boolean {
        var i = start
        repeat(msg.u16(6) + msg.u16(8) + msg.u16(10)) {
            i = skipName(msg, i)
            if (i < 0 || i + 10 > msg.size) return false
            visit(i)
            i += 10 + msg.u16(i + 8)
        }
        return i == msg.size
    }

    /** The position after the name at [at], or -1 if it's malformed. A pointer ends a name. */
    private fun skipName(msg: ByteArray, at: Int): Int {
        var i = at
        while (i < msg.size) {
            val len = msg[i].toInt() and 0xff
            when {
                len == 0 -> return i + 1
                len and 0xc0 == 0xc0 -> return if (i + 2 <= msg.size && (msg.u16(i) and 0x3fff) in 12 until i) i + 2 else -1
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
