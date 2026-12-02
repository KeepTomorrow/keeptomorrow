package app.keeptomorrow.ui

import app.keeptomorrow.filter.Category
import org.junit.Assert.assertEquals
import org.junit.Test

class WelcomeTest {

    private val gambling = "Casinos, betting, lotteries, and case-opening and skin-gambling sites."

    @Test
    fun offersOnlyTheCategoriesInTheBuild() {
        assertEquals(
            "$gambling If you like, also crypto trading, stock and forex trading, and skin markets.",
            whatItBlocks(Category.entries),
        )
        assertEquals("$gambling If you like, also crypto trading and skin markets.", whatItBlocks(listOf(Category.CRYPTO, Category.SKINS)))
        assertEquals("$gambling If you like, also skin markets.", whatItBlocks(listOf(Category.SKINS)))
        assertEquals(gambling, whatItBlocks(emptyList())) // A build from the public repo.
    }
}
