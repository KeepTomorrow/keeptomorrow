package app.keeptomorrow.update

import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertThrows
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.IOException
import java.io.InterruptedIOException
import java.security.MessageDigest

class DownloadTest {

    @get:Rule
    val temp = TemporaryFolder()

    private val text = "example.org\n"
    private val size = text.length.toLong()
    private val sha256 = MessageDigest.getInstance("SHA-256").digest(text.toByteArray()).joinToString("") { "%02x".format(it) }

    @Test
    fun keepsOnlyFilesWithTheRightSizeAndHash() {
        val target = temp.newFile()
        Download.save(text.byteInputStream(), size, sha256, target)
        assertArrayEquals(text.toByteArray(), target.readBytes())
        assertThrows(IOException::class.java) { Download.save("example.com\n".byteInputStream(), size, sha256, target) }
        assertThrows(IOException::class.java) { Download.save("${text}x".byteInputStream(), size, sha256, target) }
    }

    @Test
    fun stopsWhenItsThreadIsInterrupted() {
        val target = temp.newFile()
        Thread.currentThread().interrupt()
        try {
            assertThrows(InterruptedIOException::class.java) { Download.save(text.byteInputStream(), size, sha256, target) }
        } finally {
            Thread.interrupted()
        }
    }
}
