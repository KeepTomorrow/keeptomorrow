package app.keeptomorrow.alerts

import org.junit.Assert.assertEquals
import org.junit.Test

class OffTimeTest {
    private val minute = 60_000L
    private val start = 1_000_000_000L

    @Test
    fun countsFromStopUntilRunningAgain() {
        val clock = OffTime.Clock()
        clock.stopped(start)
        assertEquals(30 * minute, clock.unreported(start + 30 * minute)) // Still off: counts up to now.
        clock.stopped(start + 15 * minute) // Saved while off: changes nothing.
        clock.running(start + 60 * minute)
        assertEquals(60 * minute, clock.unreported(start + 120 * minute))
    }

    @Test
    fun reportsEachStretchOnce() {
        val clock = OffTime.Clock()
        clock.stopped(start)
        clock.reported += clock.unreported(start + 10 * minute) // A check-in while it's still off.
        clock.running(start + 25 * minute)
        assertEquals(15 * minute, clock.unreported(start + 60 * minute))
    }

    @Test
    fun aRebootDropsOnlyTheTimeSinceTheLastSave() {
        val clock = OffTime.Clock()
        clock.stopped(start)
        clock.stopped(start + 15 * minute)
        clock.reported += clock.unreported(start + 20 * minute) // Reported 20 minutes, saved 15.
        clock.booted() // The phone was off for hours: not counted.
        assertEquals(0, clock.unreported(start + 10 * 60 * minute))
        clock.stopped(start + 10 * 60 * minute)
        assertEquals(5 * minute, clock.unreported(start + 10 * 60 * minute + 5 * minute))
    }

    @Test
    fun aClockSetBackCountsNothing() {
        val clock = OffTime.Clock()
        clock.stopped(start)
        clock.running(start - 60 * minute)
        assertEquals(0, clock.unreported(start))
    }
}
