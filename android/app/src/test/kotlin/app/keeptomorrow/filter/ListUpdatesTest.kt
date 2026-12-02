package app.keeptomorrow.filter

import org.bouncycastle.math.ec.rfc8032.Ed25519
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.File
import java.security.SecureRandom

class ListUpdatesTest {

    @get:Rule
    val temp = TemporaryFolder()

    private val manifest = """
        keeptomorrow-lists 1
        version 202612010400
        ${"a".repeat(64)} 123 blocklist/hagezi-gambling.txt
        ${"b".repeat(64)} 45 categories/crypto.hashes
    """.trimIndent()

    @Test
    fun acceptsOnlyTheRightSignature() {
        val (key, publicKey) = keyPair()
        val signature = sign(key, manifest)
        assertTrue(ListUpdates.verify(manifest.toByteArray(), signature, publicKey))
        assertFalse(ListUpdates.verify("$manifest\n".toByteArray(), signature, publicKey))
        assertFalse(ListUpdates.verify(manifest.toByteArray(), signature, keyPair().second))
        assertFalse(ListUpdates.verify(manifest.toByteArray(), signature.copyOf(63), publicKey))
    }

    @Test
    fun readsTheManifest() {
        val parsed = ListUpdates.parse(manifest)!!
        assertEquals(202612010400, parsed.version)
        assertEquals(listOf("blocklist/hagezi-gambling.txt", "categories/crypto.hashes"), parsed.entries.map { it.path })
        assertEquals(123L, parsed.entries[0].size)
    }

    @Test
    fun refusesUnsafeOrBrokenManifests() {
        for (path in listOf("../files/x.txt", "blocklist/../x.txt", "blocklist/x.apk", "other/x.txt", "blocklist/X.txt")) {
            assertNull(path, ListUpdates.parse(manifest.replace("categories/crypto.hashes", path)))
        }
        assertNull(ListUpdates.parse(manifest.replace("keeptomorrow-lists 1", "keeptomorrow-lists 2")))
        assertNull(ListUpdates.parse(manifest.replace(" 45 ", " 0 ")))
        assertNull(ListUpdates.parse(manifest.replace("b".repeat(64), "b".repeat(63))))
        assertNull(ListUpdates.parse(manifest.replace("categories/crypto.hashes", "blocklist/hagezi-gambling.txt")))
        assertNull(ListUpdates.parse(manifest.lines().take(2).joinToString("\n")))
    }

    @Test
    fun usesOnlyCompleteSets() {
        val dir = temp.newFolder()
        File(dir, "manifest").writeText(manifest)
        val gambling = File(dir, "blocklist/hagezi-gambling.txt").apply { parentFile!!.mkdirs(); writeBytes(ByteArray(123)) }
        File(dir, "categories/crypto.hashes").apply { parentFile!!.mkdirs(); writeBytes(ByteArray(45)) }
        assertEquals(202612010400, ListUpdates.installed(dir)?.version)
        gambling.writeBytes(ByteArray(100)) // Cut short, e.g. by a power cut.
        assertNull(ListUpdates.installed(dir))
        gambling.delete() // E.g. by a swap that was cut short.
        assertNull(ListUpdates.installed(dir))
    }

    private fun keyPair(): Pair<ByteArray, ByteArray> {
        val key = ByteArray(Ed25519.SECRET_KEY_SIZE).also { Ed25519.generatePrivateKey(SecureRandom(), it) }
        return key to ByteArray(Ed25519.PUBLIC_KEY_SIZE).also { Ed25519.generatePublicKey(key, 0, it, 0) }
    }

    private fun sign(key: ByteArray, text: String): ByteArray {
        val message = text.toByteArray()
        return ByteArray(Ed25519.SIGNATURE_SIZE).also { Ed25519.sign(key, 0, message, 0, message.size, it, 0) }
    }
}
