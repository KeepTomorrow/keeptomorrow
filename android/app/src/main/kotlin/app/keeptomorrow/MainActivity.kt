package app.keeptomorrow

import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import app.keeptomorrow.lock.Policies
import app.keeptomorrow.lock.RestrictionLevel
import app.keeptomorrow.setup.PairingNotification
import app.keeptomorrow.setup.PhoneSetup
import app.keeptomorrow.ui.App
import app.keeptomorrow.ui.AppLocale
import app.keeptomorrow.ui.KeepTomorrowTheme
import app.keeptomorrow.ui.Welcome

class MainActivity : ComponentActivity() {

    private val tick = mutableIntStateOf(0) // Bumped whenever the phone's state may have changed.
    private val approved = mutableStateOf(false) // The trusted person's PIN was right, for this visit only.

    override fun attachBaseContext(newBase: Context) {
        super.attachBaseContext(AppLocale.wrap(newBase))
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        setContent {
            KeepTomorrowTheme { App(tick.intValue, approved, ::refresh) }
        }
    }

    override fun onResume() {
        super.onResume()
        PhoneSetup.onChange = ::update
        refresh()
    }

    override fun onPause() {
        super.onPause()
        PhoneSetup.onChange = null
        approved.value = false
    }

    private fun refresh() {
        // Only run device-owner pairing when the user actually chose Strict in the full build.
        val wantsStrict = BuildConfig.SUPPORTS_STRICT && Welcome.chosenLevel(this) == RestrictionLevel.STRICT
        if (Welcome.isDone(this) && wantsStrict && !Policies.isOwner(this) && PairingNotification.canShow(this)) {
            PhoneSetup.refresh(this)
        }
        update()
    }

    private fun update() {
        // Setup is over: "Paired" isn't needed, whichever way the user came back.
        if (Policies.isOwner(this)) PairingNotification.cancel(this)
        tick.intValue++
    }

    companion object {
        /**
         * Opens the app from a notification: brings back the open app instead of stacking a second copy,
         * and closes the Settings screens the setup opened on top of it. All our notifications use this
         * one, because Android hands out a single PendingIntent for them anyway (flags don't count).
         */
        fun open(context: Context): PendingIntent {
            // Like the app icon's intent, so a later tap on the icon still finds this copy.
            val app = Intent(context, MainActivity::class.java)
                .setAction(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER)
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_CLEAR_TOP or Intent.FLAG_ACTIVITY_SINGLE_TOP)
            return PendingIntent.getActivity(context, 0, app, PendingIntent.FLAG_IMMUTABLE)
        }
    }
}
