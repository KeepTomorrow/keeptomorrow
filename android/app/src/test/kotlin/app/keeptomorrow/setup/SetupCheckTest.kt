package app.keeptomorrow.setup

import org.junit.Assert.assertEquals
import org.junit.Test

class SetupCheckTest {

    private val dumpsys = """
        User UserInfo{0:null:4c13}:
          Accounts: 4
            Account {name=a@example.com, type=com.google}
            Account {name=b@example.com, type=com.google}
            Account {name=x, type=com.osp.app.signin}
            Account {name=y, type=org.example.app}

          AccountId, Action_Type, timestamp, UID, TableName, Key
          description=Account Session {Account {name=z, type=com.whatsapp}} is received
        User UserInfo{150:Secure Folder:61010}:
          Accounts: 1
            Account {name=s, type=com.google}
    """.trimIndent()

    @Test
    fun readsAccountTypesOfTheMainUserOnly() {
        assertEquals(
            listOf(Blocker("Google", 2), Blocker("Samsung account"), Blocker("org.example.app")),
            SetupCheck.accounts(dumpsys),
        )
    }

    @Test
    fun noAccountsMeansNothingToRemove() {
        assertEquals(emptyList<Blocker>(), SetupCheck.accounts("User UserInfo{0:null:4c13}:\n  Accounts: 0\n"))
    }

    @Test
    fun findsExtraUsers() {
        val users = """
            Users:
            	UserInfo{0:null:4c13} running
            	UserInfo{95:DUAL_APP:20030} running
            	UserInfo{150:Secure Folder:61010} running
        """.trimIndent()
        assertEquals(listOf(Blocker("Dual Messenger"), Blocker("Secure Folder")), SetupCheck.extraUsers(users))
    }
}
