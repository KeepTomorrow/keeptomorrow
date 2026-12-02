package app.keeptomorrow.update

import java.io.ByteArrayOutputStream
import java.io.File
import java.io.FileOutputStream
import java.io.IOException
import java.io.InputStream
import java.io.InterruptedIOException
import java.io.OutputStream
import java.net.HttpURLConnection
import java.net.URL
import java.security.MessageDigest

/** Downloads from our server, for list and app updates. Interrupt the calling thread to stop one. */
object Download {

    /** The body of [url], if it has at most [limit] bytes. */
    fun bytes(url: String, limit: Long): ByteArray =
        ByteArrayOutputStream().also { out -> get(url) { copy(it, out, limit) } }.toByteArray()

    /** Saves [url] to [target] and checks it has [size] bytes with the given SHA-256. */
    fun file(url: String, size: Long, sha256: String, target: File) = get(url) { save(it, size, sha256, target) }

    /**
     * Writes [input] to [target] and checks it has [size] bytes with the given SHA-256. Synced,
     * so a power cut right after can't leave an empty file.
     */
    fun save(input: InputStream, size: Long, sha256: String, target: File) {
        val (actualSize, actualSha256) = FileOutputStream(target).use { out -> copy(input, out, size).also { out.fd.sync() } }
        if (actualSize != size || actualSha256 != sha256) throw IOException("Corrupt: ${target.name}")
    }

    /** Copies at most [limit] bytes, unless the thread is interrupted. Returns how many there were and their SHA-256. */
    private fun copy(input: InputStream, out: OutputStream, limit: Long): Pair<Long, String> {
        val digest = MessageDigest.getInstance("SHA-256")
        val buf = ByteArray(1 shl 16)
        var size = 0L
        while (true) {
            if (Thread.currentThread().isInterrupted) throw InterruptedIOException("Stopped")
            val n = input.read(buf)
            if (n < 0) return size to digest.digest().joinToString("") { "%02x".format(it) }
            size += n
            if (size > limit) throw IOException("Too large")
            digest.update(buf, 0, n)
            out.write(buf, 0, n)
        }
    }

    private fun <T> get(url: String, read: (InputStream) -> T): T {
        val connection = URL(url).openConnection() as HttpURLConnection
        try {
            connection.connectTimeout = 15_000
            connection.readTimeout = 30_000
            connection.setRequestProperty("User-Agent", "KeepTomorrow") // Android's default names the phone model.
            if (connection.responseCode != 200) throw IOException("HTTP ${connection.responseCode}: $url")
            return connection.inputStream.use(read)
        } finally {
            connection.disconnect()
        }
    }
}
