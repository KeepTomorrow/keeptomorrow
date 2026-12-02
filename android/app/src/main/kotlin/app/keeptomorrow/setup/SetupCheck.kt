package app.keeptomorrow.setup

/** Something Android requires gone before an app may become device owner. */
data class Blocker(val label: String, val count: Int = 1)

/** Reads shell output to find what still has to be removed: accounts and extra users. */
object SetupCheck {
    private val ACCOUNT = Regex("""^\s+Account \{name=.*, type=([^}]+)\}\s*$""") // Android's regex engine needs every brace escaped.
    private val USER = Regex("""UserInfo\{(\d+):([^:]*):""")

    private val ACCOUNT_NAMES = mapOf(
        "com.google" to "Google",
        "com.osp.app.signin" to "Samsung account",
        "com.whatsapp" to "WhatsApp",
        "org.telegram.messenger" to "Telegram",
        "com.microsoft.workaccount" to "Microsoft work or school account",
        "com.microsoft.office" to "Microsoft Office",
        "com.microsoft.office.outlook.USER_ACCOUNT" to "Outlook",
        "com.microsoft.skydrive" to "OneDrive",
        "com.reddit.account" to "Reddit",
        "com.twitter.android.auth.login" to "X (Twitter)",
    )

    /** Accounts on the main user, from `dumpsys account`. Only types are read, never names. */
    fun accounts(dumpsys: String): List<Blocker> {
        val mainUser = dumpsys.substringAfter("User UserInfo{0:", "").substringBefore("User UserInfo{")
        return mainUser.lines()
            .mapNotNull { ACCOUNT.find(it)?.groupValues?.get(1) }
            .groupingBy { ACCOUNT_NAMES[it] ?: it }
            .eachCount()
            .map { (label, count) -> Blocker(label, count) }
            .sortedBy { it.label }
    }

    /** Users other than the main one (Secure Folder, Dual Messenger, Private Space, work profiles), from `pm list users`. */
    fun extraUsers(pmListUsers: String): List<Blocker> =
        USER.findAll(pmListUsers)
            .filter { it.groupValues[1] != "0" }
            .map { match ->
                when (val name = match.groupValues[2]) {
                    "DUAL_APP" -> Blocker("Dual Messenger")
                    "", "null" -> Blocker("Extra user or profile ${match.groupValues[1]}")
                    else -> Blocker(name)
                }
            }
            .toList()
}
