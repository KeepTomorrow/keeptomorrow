package app.keeptomorrow.lock

import java.security.MessageDigest
import java.security.SecureRandom
import javax.crypto.SecretKeyFactory
import javax.crypto.spec.PBEKeySpec

/** The trusted person's PIN, stored only as a slow salted hash. */
object Pin {
    const val MIN_LENGTH = 4
    private const val ITERATIONS = 120_000
    private const val FREE_TRIES = 3
    private const val FIRST_WAIT_MS = 30_000L
    private const val MAX_WAIT_MS = 24 * 60 * 60 * 1000L

    class Hash(val salt: ByteArray, val hash: ByteArray, val iterations: Int)

    fun isValid(pin: String): Boolean = pin.length >= MIN_LENGTH && pin.all { it in '0'..'9' }

    fun hash(pin: String): Hash {
        val salt = ByteArray(16).also { SecureRandom().nextBytes(it) }
        return Hash(salt, derive(pin, salt, ITERATIONS), ITERATIONS)
    }

    fun matches(pin: String, stored: Hash): Boolean =
        MessageDigest.isEqual(derive(pin, stored.salt, stored.iterations), stored.hash)

    /** Wait before the next try: none after 1 or 2 wrong tries, then 30 s doubling up to a day. */
    fun waitAfter(failures: Int): Long =
        if (failures < FREE_TRIES) 0 else minOf(FIRST_WAIT_MS shl minOf(failures - FREE_TRIES, 12), MAX_WAIT_MS)

    private fun derive(pin: String, salt: ByteArray, iterations: Int): ByteArray {
        val spec = PBEKeySpec(pin.toCharArray(), salt, iterations, 256)
        try {
            return SecretKeyFactory.getInstance("PBKDF2WithHmacSHA256").generateSecret(spec).encoded
        } finally {
            spec.clearPassword()
        }
    }
}
