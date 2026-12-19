package app.keeptomorrow.alerts

import app.keeptomorrow.FakeServer
import app.keeptomorrow.lock.LockState
import app.keeptomorrow.lock.UnlockMode
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.IOException
import java.net.ServerSocket

class AlertsTest {
    private val day = 24 * 60 * 60 * 1000L
    private val now = 100 * day
    private val device = "/api/devices/$ID"
    private val locked = LockState(locked = true, mode = UnlockMode.TRUSTED_PERSON)

    @Volatile
    private var trustedAnswer = 200

    @Volatile
    private var confirmed = false

    /** Our server, as far as the app needs it. It knows the device with [SECRET] only. */
    private fun server() = FakeServer { request ->
        when {
            request.toString() == "POST /api/devices" -> 201 to """{"id":"$ID","secret":"$SECRET"}"""
            "Authorization: Bearer $SECRET" !in request.headers -> 401 to """{"error":"unauthorized"}"""
            request.path.endsWith("/trusted") -> trustedAnswer to "{}"
            request.method == "GET" -> 200 to """{"trusted":{"email":"sam@example.com","name":null,"confirmed":$confirmed}}"""
            else -> 200 to """{"ok":true}"""
        }
    }

    /** The user chose Sam, and maybe the phone registered already. */
    private fun chosen(registered: Api.Device? = null) = AlertState(
        contact = Contact("sam@example.com", "Alex"),
        confirmsWanted = 1,
        device = registered,
        confirmsSent = if (registered != null) 1 else 0,
    )

    private fun sync(server: FakeServer, state: AlertState, lock: LockState = locked, at: Long = now) =
        Alerts.sync(state, lock, Api(server.url), at) {}

    @Test
    fun reportsHowLongProtectionWasOff() = server().use { server ->
        val state = chosen(Api.Device(ID, SECRET))
        Alerts.sync(state, locked, Api(server.url), now, offMinutes = 400) {}
        assertEquals("""{"off_minutes":400}""", server.requests.single { it.path.endsWith("/check-in") }.body)
    }

    private fun events(server: FakeServer) = server.requests.filter { it.path.endsWith("/events") }.map { it.body }

    @Test
    fun registersAndAsksTheTrustedPersonToConfirm() = server().use { server ->
        val state = chosen()
        assertEquals("sam@example.com" to Trusted.SENDING, Alerts.status(state))
        sync(server, state)
        assertEquals(listOf("POST /api/devices", "PUT $device/trusted", "POST $device/check-in", "GET $device"), server.asked())
        assertEquals("""{"email":"sam@example.com","name":"Alex"}""", server.requests[1].body)
        assertEquals(SECRET, state.device?.secret)
        assertEquals("sam@example.com" to Trusted.WAITING, Alerts.status(state))

        confirmed = true
        sync(server, state)
        assertEquals(listOf("POST $device/check-in", "GET $device"), server.asked().drop(4))
        assertEquals(Trusted.CONFIRMED, Alerts.status(state)?.second)
    }

    @Test
    fun keepsWhatItCouldNotSendForLater() {
        val offline = ServerSocket(0).use { "http://127.0.0.1:${it.localPort}" }
        val state = chosen()
        assertThrows(IOException::class.java) { Alerts.sync(state, locked, Api(offline), now) {} }
        assertNull(state.device)
        assertEquals(Trusted.SENDING, Alerts.status(state)?.second)
        server().use { sync(it, state) }
        assertEquals(Trusted.WAITING, Alerts.status(state)?.second)
    }

    @Test
    fun registersAgainWhenTheServerForgotThePhone() = server().use { server ->
        val state = chosen(Api.Device(ID, "cd".repeat(32))).apply { trusted = Trusted.CONFIRMED }
        sync(server, state)
        assertEquals(
            listOf("POST $device/check-in", "POST /api/devices", "PUT $device/trusted", "POST $device/check-in", "GET $device"),
            server.asked(),
        )
        assertEquals(SECRET, state.device?.secret)
        assertEquals(Trusted.WAITING, Alerts.status(state)?.second) // A new confirm email.
    }

    @Test
    fun saysWhenTheConfirmEmailDidNotGoOut() = server().use { server ->
        val state = chosen()
        trustedAnswer = 429
        sync(server, state) // Not tried again before the daily check-in.
        assertEquals(Trusted.LIMITED, Alerts.status(state)?.second)
        assertEquals(listOf("POST /api/devices", "PUT $device/trusted", "POST $device/check-in"), server.asked())

        trustedAnswer = 502
        assertThrows(IOException::class.java) { sync(server, state) } // Tried again soon.
        assertEquals(Trusted.NOT_SENT, Alerts.status(state)?.second)
        state.contact = Contact("kim@example.com", null)
        state.confirmsWanted++ // Not tried yet.
        assertEquals(Trusted.SENDING, Alerts.status(state)?.second)

        trustedAnswer = 200
        sync(server, state)
        assertEquals(Trusted.WAITING, Alerts.status(state)?.second)
        state.confirmsWanted++ // "Send the confirm email again"
        assertEquals(Trusted.SENDING, Alerts.status(state)?.second)
    }

    @Test
    fun showsWhenTheTrustedPersonStoppedTheEmails() {
        FakeServer { 200 to """{"trusted":null}""" }.use { server ->
            val state = chosen(Api.Device(ID, SECRET))
            Alerts.sync(state, locked, Api(server.url), now) {}
            assertEquals(Trusted.STOPPED, Alerts.status(state)?.second)
        }
    }

    @Test
    fun tellsTheServerAboutUnlockRequests() = server().use { server ->
        val state = chosen(Api.Device(ID, SECRET))
        val lock = LockState(locked = true, mode = UnlockMode.TRUSTED_PERSON, unlockRequestedAt = now)
        sync(server, state, lock)
        sync(server, state, lock, now + day) // Once per request.
        lock.unlockRequestedAt = 0
        sync(server, state, lock)
        lock.unlockRequestedAt = now - 5 * day // Sent late: the server hears the days still to wait.
        sync(server, state, lock)
        sync(server, state, lock, now + 30 * day) // Lapsed, two days after it opened.
        lock.unlockRequestedAt = now - 31 * day // Sent once it's open already.
        sync(server, state, lock)
        assertEquals(
            listOf(
                """{"type":"unlock_requested","days":30}""",
                """{"type":"unlock_cancelled"}""",
                """{"type":"unlock_requested","days":25}""",
                """{"type":"unlock_cancelled"}""",
                """{"type":"unlock_requested","days":0}""",
            ),
            events(server),
        )
    }

    @Test
    fun tellsTheServerAboutANewRequestMadeBeforeItHeardTheOldOneEnded() = server().use { server ->
        val state = chosen(Api.Device(ID, SECRET))
        val lock = LockState(locked = true, mode = UnlockMode.TRUSTED_PERSON, unlockRequestedAt = now)
        sync(server, state, lock)
        lock.unlockRequestedAt = now + 32 * day // It lapsed, and the user asked again, before a sync.
        sync(server, state, lock, now + 32 * day)
        lock.unlockRequestedAt = now + 33 * day // A change with the PIN ended it, and the user asked again.
        sync(server, state, lock, now + 33 * day)
        assertEquals(
            listOf(
                """{"type":"unlock_requested","days":30}""",
                """{"type":"unlock_cancelled"}""",
                """{"type":"unlock_requested","days":30}""",
                """{"type":"unlock_cancelled"}""",
                """{"type":"unlock_requested","days":30}""",
            ),
            events(server),
        )
    }

    @Test
    fun deletesThePhoneWhenTheLockIsRemoved() = server().use { server ->
        val state = chosen(Api.Device(ID, SECRET)).apply {
            contact = null
            removals = 1
        }
        sync(server, state, LockState())
        sync(server, state, LockState())
        assertEquals(listOf("DELETE $device"), server.asked())
        assertNull(state.device)
    }

    @Test
    fun deletesTheOldPhoneFirstWhenLockedAgainBeforeItCouldSync() = server().use { server ->
        val state = chosen(Api.Device(ID, SECRET)).apply {
            contact = Contact("kim@example.com", null)
            confirmsWanted = 2
            removals = 1
        }
        sync(server, state)
        assertEquals(
            listOf("DELETE $device", "POST /api/devices", "PUT $device/trusted", "POST $device/check-in", "GET $device"),
            server.asked(),
        )
        assertEquals("""{"email":"kim@example.com","name":null}""", server.requests[2].body)
    }

    @Test
    fun forgetsAPhoneTheServerForgotAlready() = server().use { server ->
        val state = AlertState(device = Api.Device(ID, "cd".repeat(32)), removals = 1)
        sync(server, state, LockState())
        assertEquals(listOf("DELETE $device"), server.asked())
        assertNull(state.device)
    }

    @Test
    fun sendsNothingWithoutConsent() = server().use { server ->
        sync(server, AlertState(), locked)
        sync(server, chosen(), LockState(locked = true, mode = UnlockMode.WAITING_PERIOD))
        assertEquals(emptyList<String>(), server.asked())
    }

    @Test
    fun asksTheSamePersonAgainOnlyAfterTheyStopped() {
        val state = chosen(Api.Device(ID, SECRET))
        assertFalse(Alerts.mustSend(state, Contact("sam@example.com", "Alex")))
        assertTrue(Alerts.mustSend(state, Contact("sam@example.com", null)))
        assertTrue(Alerts.mustSend(state, Contact("kim@example.com", "Alex")))
        assertTrue(Alerts.mustSend(state, null))
        state.trusted = Trusted.STOPPED
        assertTrue(Alerts.mustSend(state, Contact("sam@example.com", "Alex")))
    }

    @Test
    fun checksTheAddressAndNameLikeTheServer() {
        assertEquals("sam@example.com", Contact.email(" Sam@Example.com "))
        for (bad in listOf("", "sam", "sam@", "@example.com", "sam@example", "sam smith@example.com", "sam\u00a0x@example.com",
            "<sam@example.com>", "${"s".repeat(250)}@example.com")) {
            assertNull(bad, Contact.email(bad))
        }
        for (bad in listOf("visit spam.example", "x".repeat(41), "Alex\nBuy now", "<b>Alex</b>", "R2D2")) {
            assertFalse(bad, Contact.isName(bad))
        }
        for (good in listOf("", "Anne-Marie", "José", "O'Brien")) assertTrue(good, Contact.isName(good))
        assertNull(Contact.of("sam@example.com", "R2D2"))
        assertNull(Contact.of("sam@example.com", " ")?.name)
    }
}
