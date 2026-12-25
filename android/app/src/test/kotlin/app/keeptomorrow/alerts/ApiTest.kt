package app.keeptomorrow.alerts

import app.keeptomorrow.FakeServer
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.IOException

const val ID = "0b6f3c1e-5d2a-4e8f-9a7b-1c2d3e4f5a6b"
val SECRET = "ab".repeat(32)

class ApiTest {
    private val device = Api.Device(ID, SECRET)

    @Volatile
    private var trusted = "null"

    @Test
    fun registersWithoutSayingWhichPhoneItIs() {
        FakeServer { 201 to """{"id":"$ID","secret":"$SECRET"}""" }.use { server ->
            val registered = Api(server.url).register()
            assertEquals(ID, registered.id)
            assertEquals(SECRET, registered.secret)
            val request = server.requests.single()
            assertEquals("POST /api/devices", request.toString())
            assertEquals("""{"platform":"android","mode":"trusted"}""", request.body)
            assertTrue("User-Agent: KeepTomorrow" in request.headers) // Not the default, which names the phone.
            assertTrue(request.headers.none { it.startsWith("Authorization") })
        }
    }

    @Test
    fun refusesARegistrationWithoutIdAndSecret() {
        FakeServer { 201 to """{"id":"$ID"}""" }.use { server ->
            assertThrows(IOException::class.java) { Api(server.url).register() }
        }
    }

    @Test
    fun sendsTheSecretAndJson() {
        FakeServer { 200 to """{"ok":true}""" }.use { server ->
            val api = Api(server.url)
            api.setTrusted(device, "sam\\\"x@example.com", "José")
            api.setTrusted(device, "sam@example.com", null)
            api.unlockRequested(device, 30)
            api.unlockCancelled(device)
            api.checkIn(device, 0)
            api.remove(device)
            val path = "/api/devices/$ID"
            assertEquals(
                listOf("PUT $path/trusted", "PUT $path/trusted", "POST $path/events", "POST $path/events", "POST $path/check-in", "DELETE $path"),
                server.asked(),
            )
            assertEquals(
                listOf(
                    """{"email":"sam\\\"x@example.com","name":"José"}""",
                    """{"email":"sam@example.com","name":null}""",
                    """{"type":"unlock_requested","days":30}""",
                    """{"type":"unlock_cancelled"}""",
                    """{"off_minutes":0}""",
                    "",
                ),
                server.requests.map { it.body },
            )
            assertTrue(server.requests.all { "Authorization: Bearer $SECRET" in it.headers })
            assertTrue(server.requests.dropLast(1).all { "Content-Type: application/json" in it.headers })
        }
    }

    @Test
    fun sendsOptionalLocaleWhenSettingTrustedPerson() {
        FakeServer { 200 to """{"ok":true}""" }.use { server ->
            Api(server.url).setTrusted(device, "sam@example.com", "Alex", "de")
            assertEquals("""{"email":"sam@example.com","name":"Alex","locale":"de"}""", server.requests.single().body)
        }
    }

    @Test
    fun readsWhetherTheTrustedPersonConfirmed() {
        FakeServer { 200 to """{"platform":"android","mode":"trusted","unlock_ready_at":null,"trusted":$trusted}""" }
            .use { server ->
                val api = Api(server.url)
                assertNull(api.confirmed(device))
                trusted = """{"email":"sam@example.com","name":"Alex","confirmed":false}"""
                assertEquals(false, api.confirmed(device))
                trusted = """{"email":"sam@example.com","name":null,"confirmed":true}"""
                assertEquals(true, api.confirmed(device))
                assertEquals("GET /api/devices/$ID", server.asked().last())
            }
    }

    @Test
    fun saysWhatTheServerRefused() {
        for (code in listOf(400, 401, 429, 502)) {
            FakeServer { code to """{"error":"no"}""" }.use { server ->
                assertEquals(code, assertThrows(Api.Refused::class.java) { Api(server.url).checkIn(device, 0) }.code)
            }
        }
    }
}
