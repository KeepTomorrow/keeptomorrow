package app.keeptomorrow.lock

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertSame
import org.junit.Assert.assertTrue
import org.junit.Test

class UnlockTest {

    private val day = 24 * 60 * 60 * 1000L
    private val state = LockState(locked = true, pin = Pin.hash("4821"))

    @Test
    fun rightPinOpensAndResetsFailures() {
        Unlock.tryPin(state, "0000", now = 0)
        assertSame(Unlock.PinResult.Ok, Unlock.tryPin(state, "4821", now = 0))
        assertEquals(0, state.failures)
    }

    @Test
    fun wrongPinsMakeYouWaitLongerAndLonger() {
        repeat(3) { assertSame(Unlock.PinResult.Wrong, Unlock.tryPin(state, "1111", now = 0)) }
        val wait = Unlock.tryPin(state, "4821", now = 1000)
        assertTrue(wait is Unlock.PinResult.TryLater) // Even the right PIN waits.
        assertSame(Unlock.PinResult.Wrong, Unlock.tryPin(state, "1111", now = 30_000))
        assertEquals(60_000L, Pin.waitAfter(state.failures))
        assertEquals(day, Pin.waitAfter(100)) // Capped at a day.
    }

    @Test
    fun pinsMustBeFourDigitsOrMore() {
        assertTrue(Pin.isValid("0123"))
        assertFalse(Pin.isValid("123"))
        assertFalse(Pin.isValid("12a4"))
    }

    @Test
    fun waitingPeriodOpensAfterSevenDays() {
        val waiting = LockState(locked = true, mode = UnlockMode.WAITING_PERIOD)
        assertNull(Unlock.readyAt(waiting))
        Unlock.request(waiting, now = day)
        Unlock.request(waiting, now = 3 * day) // Asking again doesn't restart it.
        assertFalse(Unlock.isReady(waiting, now = 7 * day))
        assertTrue(Unlock.isReady(waiting, now = 8 * day))
        Unlock.cancelRequest(waiting)
        assertFalse(Unlock.isReady(waiting, now = 9 * day))
        Unlock.request(waiting, now = 9 * day)
        Unlock.cancelRequest(waiting)
        assertNull(Unlock.readyAt(waiting))
        Unlock.request(waiting, now = 11 * day)
        assertEquals(18 * day, Unlock.readyAt(waiting))
    }

    @Test
    fun anUnusedUnlockLapsesAfterTwoDays() {
        val waiting = LockState(locked = true, mode = UnlockMode.WAITING_PERIOD)
        Unlock.request(waiting, now = day)
        assertTrue(Unlock.isReady(waiting, now = 9 * day))
        assertFalse(Unlock.isReady(waiting, now = 10 * day))
        assertTrue(Unlock.hasLapsed(waiting, now = 10 * day))
    }

    @Test
    fun trustedPersonModeHasAThirtyDayEscape() {
        Unlock.request(state, now = day)
        assertFalse(Unlock.isReady(state, now = 30 * day))
        assertTrue(Unlock.isReady(state, now = 31 * day))
    }

    @Test
    fun upgradingLevelNeedsNoUnlockButDowngradingDoes() {
        assertTrue(Unlock.isUpgrade(RestrictionLevel.LIGHT, RestrictionLevel.STANDARD))
        assertTrue(Unlock.isUpgrade(RestrictionLevel.STANDARD, RestrictionLevel.STRICT))
        assertFalse(Unlock.needsUnlockForLevel(RestrictionLevel.LIGHT, RestrictionLevel.STANDARD))
        assertFalse(Unlock.needsUnlockForLevel(RestrictionLevel.STANDARD, RestrictionLevel.STRICT))

        assertTrue(Unlock.isDowngrade(RestrictionLevel.STRICT, RestrictionLevel.STANDARD))
        assertTrue(Unlock.isDowngrade(RestrictionLevel.STRICT, RestrictionLevel.LIGHT))
        assertTrue(Unlock.isDowngrade(RestrictionLevel.STANDARD, RestrictionLevel.LIGHT))
        assertTrue(Unlock.needsUnlockForLevel(RestrictionLevel.STRICT, RestrictionLevel.STANDARD))
        assertTrue(Unlock.needsUnlockForLevel(RestrictionLevel.STRICT, RestrictionLevel.LIGHT))
        assertTrue(Unlock.needsUnlockForLevel(RestrictionLevel.STANDARD, RestrictionLevel.LIGHT))
    }
}
