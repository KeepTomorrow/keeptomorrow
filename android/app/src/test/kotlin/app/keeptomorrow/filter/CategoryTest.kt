package app.keeptomorrow.filter

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class CategoryTest {

    @Test
    fun switchingOnAlwaysWorks() {
        assertTrue(Category.canChange(isOn = false, wantOn = true, approved = false))
        assertTrue(Category.canChange(isOn = true, wantOn = true, approved = false))
    }

    @Test
    fun switchingOffNeedsApproval() {
        assertFalse(Category.canChange(isOn = true, wantOn = false, approved = false))
        assertTrue(Category.canChange(isOn = true, wantOn = false, approved = true))
    }

    @Test
    fun onlyCategoriesWithAListInTheBuildAreAvailable() {
        val all = arrayOf("crypto.hashes", "trading.hashes", "skins.hashes")
        assertEquals(Category.entries, Category.available(all))
        assertEquals(listOf(Category.CRYPTO, Category.SKINS), Category.available(arrayOf("skins.hashes", "crypto.hashes")))
        assertEquals(emptyList<Category>(), Category.available(arrayOf("crypto.txt", "notes.md"))) // Only hashed lists count.
        assertEquals(emptyList<Category>(), Category.available(emptyArray())) // A build from the public repo.
    }
}
