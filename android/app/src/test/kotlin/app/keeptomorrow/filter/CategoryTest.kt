package app.keeptomorrow.filter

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
}
