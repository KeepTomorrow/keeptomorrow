package app.keeptomorrow.setup

import android.content.Context

/** No-op in the Google Play edition, where device-owner setup (and Kadb) isn't included. */
object PhoneSetup {

    sealed interface Step {
        data object NeedWifi : Step
        data object NeedDeveloperOptions : Step
        data object NeedWirelessDebugging : Step
        data object WaitingForCode : Step
        class Working(val what: String) : Step
        class NeedCleanup(val blockers: List<Blocker>) : Step
        data object Done : Step
        class Failed(val reason: String) : Step
    }

    val step: Step = Step.Done
    var onChange: (() -> Unit)? = null

    fun refresh(context: Context) {}
    fun onPairingCode(context: Context, code: String) {}
}
