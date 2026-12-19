package app.keeptomorrow.filter

import java.io.InputStream
import java.nio.ByteBuffer

/**
 * Blocked domains, stored as sorted 64-bit hashes to keep large lists small in memory.
 * A domain is blocked when it or any of its parent domains is on the list.
 */
class Blocklist private constructor(private val hashes: LongArray) {

    val size: Int get() = hashes.size

    fun isBlocked(domain: String): Boolean {
        var name = normalize(domain) ?: return false
        while (true) {
            if (hashes.binarySearch(hash(name)) >= 0) return true
            val dot = name.indexOf('.')
            if (dot < 0) return false
            name = name.substring(dot + 1)
        }
    }

    /** Only the name itself, as for app package names, where a "parent" means nothing. */
    fun hasExactly(name: String): Boolean = normalize(name)?.let { hashes.binarySearch(hash(it)) >= 0 } == true

    /** Collects entries from any number of lists without holding the text in memory. */
    class Builder {
        private var items = LongArray(1024)
        private var count = 0

        fun add(lines: Sequence<String>): Builder {
            for (line in lines) append(hash(parseLine(line) ?: continue))
            return this
        }

        /** Adds already hashed entries: 8-byte big-endian numbers, as scripts/hash_lists.py writes them. */
        private fun addHashes(bytes: ByteArray): Builder {
            val hashes = ByteBuffer.wrap(bytes).asLongBuffer()
            while (hashes.hasRemaining()) append(hashes.get())
            return this
        }

        /** A list file: `.hashes` for our own lists (unreadable in the app), text for the rest. */
        fun addFile(name: String, input: InputStream): Builder = input.use {
            if (name.endsWith(".hashes")) addHashes(it.readBytes()) else it.bufferedReader().useLines(::add)
        }

        private fun append(hash: Long) {
            if (count == items.size) items = items.copyOf(count * 2)
            items[count++] = hash
        }

        fun build(): Blocklist {
            val sorted = items.copyOf(count).apply { sort() }
            var unique = 0
            for (h in sorted) if (unique == 0 || sorted[unique - 1] != h) sorted[unique++] = h
            return Blocklist(sorted.copyOf(unique))
        }
    }

    companion object {
        private val HOSTS_ADDRESSES = setOf("0.0.0.0", "127.0.0.1", "::", "::1")
        private val WHITESPACE = Regex("\\s+")

        /** One entry: a plain domain, a hosts-file line or a `||domain^` rule. */
        internal fun parseLine(line: String): String? {
            val text = line.substringBefore('#').trim()
            if (text.isEmpty() || text[0] == '!') return null
            val parts = if (text.any { it.isWhitespace() }) text.split(WHITESPACE) else listOf(text)
            val entry = if (parts.size > 1 && parts[0] in HOSTS_ADDRESSES) parts[1] else parts[0]
            return normalize(entry.removePrefix("||").removeSuffix("^").removePrefix("*."))
        }

        /** Lowercase, no trailing dot, at least two labels. Returns null for anything else. */
        internal fun normalize(domain: String): String? {
            val name = domain.trim().trimEnd('.').lowercase()
            if (name.length !in 3..253 || '.' !in name || name[0] == '.' || ".." in name) return null
            return if (name.all { it in 'a'..'z' || it in '0'..'9' || it == '-' || it == '_' || it == '.' }) name else null
        }

        /** FNV-1a. Collisions are negligible at list sizes in the millions. */
        internal fun hash(name: String): Long {
            var h = -0x340d631b7bdddcdbL
            for (c in name) {
                h = h xor c.code.toLong()
                h *= 0x100000001b3L
            }
            return h
        }
    }
}
