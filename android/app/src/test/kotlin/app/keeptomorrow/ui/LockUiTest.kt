package app.keeptomorrow.ui

import app.keeptomorrow.filter.Category
import app.keeptomorrow.lock.RestrictionLevel
import app.keeptomorrow.lock.UnlockMode
import app.keeptomorrow.ui.LockStep.CATEGORIES
import app.keeptomorrow.ui.LockStep.CONFIRM
import app.keeptomorrow.ui.LockStep.EMAIL
import app.keeptomorrow.ui.LockStep.MODE
import app.keeptomorrow.ui.LockStep.PIN
import org.junit.Assert.assertEquals
import org.junit.Test

class LockUiTest {

    private val all = Category.entries

    @Test
    fun aNewLockOffersTheCategories() {
        assertEquals(listOf(MODE, PIN, EMAIL, CATEGORIES, CONFIRM), lockSteps(UnlockMode.TRUSTED_PERSON, changing = false, all))
        assertEquals(listOf(MODE, CATEGORIES, CONFIRM), lockSteps(UnlockMode.WAITING_PERIOD, changing = false, all))
    }

    @Test
    fun changingALockLeavesTheCategoriesAlone() {
        // Switching one off there would be a second action from one unlock.
        assertEquals(listOf(MODE, PIN, EMAIL, CONFIRM), lockSteps(UnlockMode.TRUSTED_PERSON, changing = true, all))
        assertEquals(listOf(MODE, CONFIRM), lockSteps(UnlockMode.WAITING_PERIOD, changing = true, all))
    }

    @Test
    fun aBuildWithoutCategoryListsSkipsThem() {
        assertEquals(listOf(MODE, PIN, EMAIL, CONFIRM), lockSteps(UnlockMode.TRUSTED_PERSON, changing = false, emptyList()))
        assertEquals(listOf(MODE, CONFIRM), lockSteps(UnlockMode.WAITING_PERIOD, changing = false, emptyList()))
    }

    @Test
    fun lightLevelSkipsUnlockSteps() {
        assertEquals(listOf(CATEGORIES, CONFIRM), lockSteps(null, changing = false, all, RestrictionLevel.LIGHT))
        assertEquals(listOf(CONFIRM), lockSteps(null, changing = false, emptyList(), RestrictionLevel.LIGHT))
    }
}
