package app.keeptomorrow.filter

import app.keeptomorrow.BuildConfig
import java.net.HttpURLConnection
import java.net.URL

/** "This site is wrongly blocked" reports. Only the domain is sent, nothing about the phone. */
object Reports {
    private const val ENDPOINT = BuildConfig.SERVER_URL + "/api/report"
    private val SCHEME = Regex("""(^|[\s<("'\[])[A-Za-z][A-Za-z0-9+.-]*://""")

    /** The domain in what the user typed: a name or a pasted link. Null if there isn't one. */
    fun domainFrom(input: String): String? {
        val text = input.trim()
        // A scheme counts at the start of a word or after a bracket or quote, not inside a link:
        // "a.example/?next=https://b.example" stays a.example.
        val link = SCHEME.find(text)?.let { text.substring(it.range.last + 1) } ?: text
        val host = link.substringBefore('/').substringBefore('?').substringBefore('#')
            .substringAfterLast('@').substringBefore(':')
        return Blocklist.normalize(host)
    }

    /** Sends a report. Call off the main thread. Returns false if it didn't arrive. */
    fun send(domain: String, endpoint: String = ENDPOINT): Boolean = runCatching {
        val connection = URL(endpoint).openConnection() as HttpURLConnection
        try {
            connection.requestMethod = "POST"
            connection.doOutput = true
            connection.connectTimeout = 10_000
            connection.readTimeout = 10_000
            connection.setRequestProperty("Content-Type", "application/json")
            connection.setRequestProperty("User-Agent", "KeepTomorrow") // Android's default names the phone model.
            // normalize() only lets through letters, digits, dots, dashes and underscores, so no escaping is needed.
            connection.outputStream.use { it.write("""{"domain":"$domain"}""".toByteArray()) }
            connection.responseCode in 200..299
        } finally {
            connection.disconnect()
        }
    }.getOrDefault(false)
}
