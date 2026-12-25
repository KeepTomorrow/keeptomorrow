package app.keeptomorrow.alerts

import app.keeptomorrow.BuildConfig
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL

/** Our server's device API (server/README.md). Blocking: call off the main thread. */
class Api(private val server: String = BuildConfig.SERVER_URL) {

    /** This phone at the server, which keeps only a hash of the secret. */
    class Device(val id: String, val secret: String)

    /** The server answered with an error, e.g. 401 when it doesn't know the device (anymore). */
    class Refused(val code: Int) : IOException("HTTP $code")

    fun register(): Device {
        val answer = call("POST", "/api/devices", null, """{"platform":"android","mode":"trusted"}""")
        val id = ID.find(answer)?.groupValues?.get(1)
        val secret = SECRET.find(answer)?.groupValues?.get(1)
        if (id == null || secret == null) throw IOException("Bad answer")
        return Device(id, secret)
    }

    /** Emails [email] a link to confirm. [name] is the user's first name, for the emails after that. */
    fun setTrusted(device: Device, email: String, name: String?, locale: String? = null) {
        val localeField = locale?.let { ""","locale":${quote(it)}""" } ?: ""
        call("PUT", device, "/trusted", """{"email":${quote(email)},"name":${name?.let(::quote) ?: "null"}$localeField}""")
    }

    /** [offMinutes]: how long protection was off since the last check-in. */
    fun checkIn(device: Device, offMinutes: Int) {
        call("POST", device, "/check-in", """{"off_minutes":$offMinutes}""")
    }

    fun unlockRequested(device: Device, days: Int) {
        call("POST", device, "/events", """{"type":"unlock_requested","days":$days}""")
    }

    fun unlockCancelled(device: Device) {
        call("POST", device, "/events", """{"type":"unlock_cancelled"}""")
    }

    /** Ends the trusted person without an email, as when the lock switches to a waiting period. */
    fun leave(device: Device) {
        call("PATCH", device, "", """{"mode":"waiting"}""")
    }

    /** The lock was removed: a confirmed trusted person gets an email, then the server deletes the device. */
    fun remove(device: Device) {
        call("DELETE", device, "")
    }

    /** Whether the trusted person confirmed. Null if there's none: they stopped the emails or never confirmed. */
    fun confirmed(device: Device): Boolean? = CONFIRMED.find(call("GET", device, ""))?.let { it.groupValues[1] == "true" }

    private fun call(method: String, device: Device, path: String, body: String? = null) =
        call(method, "/api/devices/${device.id}$path", device.secret, body)

    private fun call(method: String, path: String, secret: String?, body: String?): String {
        val connection = URL(server + path).openConnection() as HttpURLConnection
        try {
            connection.requestMethod = method
            connection.connectTimeout = 10_000
            connection.readTimeout = 10_000
            connection.setRequestProperty("User-Agent", "KeepTomorrow") // Android's default names the phone model.
            if (secret != null) connection.setRequestProperty("Authorization", "Bearer $secret")
            if (body != null) {
                connection.doOutput = true
                connection.setRequestProperty("Content-Type", "application/json")
                connection.outputStream.use { it.write(body.toByteArray()) }
            }
            if (connection.responseCode !in 200..299) throw Refused(connection.responseCode)
            return connection.inputStream.use { it.readBytes() }.decodeToString()
        } finally {
            connection.disconnect()
        }
    }

    private companion object {
        val ID = Regex(""""id":"([0-9a-f-]{36})"""")
        val SECRET = Regex(""""secret":"([0-9a-f]{64})"""")
        val CONFIRMED = Regex(""""confirmed":(true|false)""") // The server never lets a quote into an address or name.

        fun quote(text: String) = buildString {
            append('"')
            for (c in text) when {
                c == '"' || c == '\\' -> append('\\').append(c)
                c < ' ' -> append("\\u%04x".format(c.code))
                else -> append(c)
            }
            append('"')
        }
    }
}
