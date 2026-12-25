package app.keeptomorrow.filter

import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File

/** Checks the always-on lists put in place by scripts/update-lists.sh. */
class BundledListTest {

    private val list = File("src/main/assets/blocklist").listFiles()!!
        .fold(Blocklist.Builder()) { builder, file -> builder.addFile(file.name, file.inputStream()) }
        .build()

    @Test
    fun blocksCaseBattleAndSkinSites() {
        for (site in listOf("csgoroll.com", "clash.gg", "hellcase.com", "key-drop.com", "rustclash.com", "bandit.camp")) {
            assertTrue(site, list.isBlocked("www.$site"))
        }
    }

    @Test
    fun blocksEncryptedDnsThatCouldSkipTheFilter() {
        for (host in listOf("chrome.cloudflare-dns.com", "dns.google", "dns.nextdns.io")) {
            assertTrue(host, list.isBlocked(host))
        }
    }

    @Test
    fun gamblingAppListLeavesEverydayAppsAlone() {
        val file = File("src/main/assets/${GamblingApps.LIST}")
        if (!file.exists()) return // Builds from the public repo have no private lists.
        val apps = Blocklist.Builder().addFile(file.name, file.inputStream()).build()
        assertTrue(apps.hasExactly("com.draftkings.sportsbook"))
        val everyday = listOf(
            "com.android.chrome", "com.whatsapp", "com.google.android.youtube", "com.espn.score_center",
            "com.fivemobile.thescore", "com.sleeperbot", "com.livescore", "com.dream11.fantasy.cricket.football.kabaddi",
        )
        for (app in everyday) assertFalse(app, apps.hasExactly(app))
    }

    @Test
    fun leavesEverydaySitesAlone() {
        for (site in listOf(
            "google.com", "play.google.com", "youtube.com", "steampowered.com", "steamcommunity.com",
            "discord.com", "twitch.tv", "paypal.com", "wikipedia.org", "example.com",
            "whatsapp.com", "web.whatsapp.com", "whatsapp.net", "g.whatsapp.net", "mmg.whatsapp.net", "wa.me",
            "signal.org", "telegram.org",
            "mitid.dk", "mobilepay.dk", "danskebank.dk", "nordea.dk", "e-boks.dk",
            "sparkasse.de", "dkb.de", "ing.de", "commerzbank.de", "deutsche-bank.de", "ausweisapp.bund.de",
            "revolut.com", "wise.com", "monzo.com", "chase.com",
        )) {
            assertFalse(site, list.isBlocked(site))
        }
    }
}
