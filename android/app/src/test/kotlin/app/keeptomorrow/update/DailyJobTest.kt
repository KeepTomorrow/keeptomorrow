package app.keeptomorrow.update

import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class DailyJobTest {

    @Test
    fun triesAnyNetworkOnceAWeekPassedWithoutACheck() {
        val day = 24 * 60 * 60 * 1000L
        assertFalse(DailyJob.overdue(checked = 10 * day, now = 16 * day))
        assertTrue(DailyJob.overdue(checked = 10 * day, now = 18 * day))
        assertTrue(DailyJob.overdue(checked = 10 * day, now = 9 * day)) // The clock went back.
    }
}
