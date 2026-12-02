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
    fun leavesEverydaySitesAlone() {
        for (site in listOf(
            "google.com", "play.google.com", "youtube.com", "steampowered.com", "steamcommunity.com",
            "discord.com", "twitch.tv", "paypal.com", "wikipedia.org", "example.com",
        )) {
            assertFalse(site, list.isBlocked(site))
        }
    }
}
