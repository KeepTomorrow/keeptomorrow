package app.keeptomorrow.setup

import android.content.Context
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import android.os.Handler
import android.os.Looper
import android.provider.Settings
import android.util.Log
import app.keeptomorrow.R
import app.keeptomorrow.lock.Policies
import com.flyfishxu.kadb.Kadb
import com.flyfishxu.kadb.cert.KadbCert
import com.flyfishxu.kadb.cert.OkioFilePrivateKeyStore
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull
import okio.Path.Companion.toOkioPath
import java.io.File

/**
 * Makes this app device owner without a PC. It pairs with the phone's own Wireless debugging, the
 * way a PC would, checks nothing is in the way, and runs the one adb command that's needed.
 */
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

    private const val TAG = "PhoneSetup"
    private const val ADB_WIFI_ENABLED = "adb_wifi_enabled"
    private const val FIND_TIMEOUT_MS = 10_000L

    @Volatile
    var step: Step = Step.NeedWifi
        private set

    /** Called on the main thread whenever [step] changes. */
    var onChange: (() -> Unit)? = null

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private val main = Handler(Looper.getMainLooper())
    private var work: Job? = null

    /** Works out the next step from the phone's settings. Call when the app comes to the front. */
    fun refresh(context: Context) {
        val app = context.applicationContext
        if (work?.isActive == true) return
        when {
            Policies.isOwner(app) -> finish(app)
            !onWifi(app) -> set(Step.NeedWifi)
            !isOn(app, Settings.Global.DEVELOPMENT_SETTINGS_ENABLED) -> set(Step.NeedDeveloperOptions)
            !isOn(app, ADB_WIFI_ENABLED) -> set(Step.NeedWirelessDebugging)
            else -> start(app) { connectAndCheck(app) }
        }
    }

    /** The 6-digit code from "Pair device with pairing code", typed into our notification. */
    fun onPairingCode(context: Context, code: String) {
        val app = context.applicationContext
        if (!Regex("""\d{6}""").matches(code.trim())) {
            return fail(app, app.getString(R.string.phone_setup_err_code_format)) // A wrong try would end the pairing.
        }
        start(app) {
            set(Step.Working(app.getString(R.string.phone_setup_working_pairing)))
            val endpoint = find(app, AdbDiscovery.PAIRING)
                ?: return@start fail(app, app.getString(R.string.phone_setup_err_no_pairing_screen))
            // The name is what Wireless debugging lists under "Paired devices".
            runCatching { Kadb.pair(endpoint.host, endpoint.port, code.trim(), name = "KeepTomorrow") }.onFailure {
                Log.w(TAG, "Pairing with ${endpoint.host}:${endpoint.port} failed", it)
                return@start fail(app, app.getString(R.string.phone_setup_err_pairing_failed))
            }
            PairingNotification.paired(app)
            connectAndCheck(app)
        }
    }

    /** Runs [block] as the setup's only work. After a failure ("Try again"), the searches start afresh. */
    private fun start(app: Context, block: suspend () -> Unit) {
        if (step is Step.Failed) AdbDiscovery.restart(app)
        work?.cancel()
        work = scope.launch { block() }
    }

    private suspend fun connectAndCheck(app: Context) {
        set(Step.Working(app.getString(R.string.phone_setup_working_connecting)))
        configureKey(app)
        // Only Wireless debugging itself: an old-style adb port would ask "Allow USB debugging?" instead.
        val endpoint = find(app, AdbDiscovery.CONNECT)
            ?: return set(Step.Failed(app.getString(R.string.phone_setup_err_wireless_unresponsive)))
        val result = runCatching {
            Kadb.create(endpoint.host, endpoint.port).use { adb ->
                val blockers = SetupCheck.accounts(adb.shell("dumpsys account").output) +
                    SetupCheck.extraUsers(adb.shell("pm list users").output)
                if (blockers.isNotEmpty()) return@use Step.NeedCleanup(blockers)
                set(Step.Working(app.getString(R.string.phone_setup_working_setting_up)))
                val reply = adb.shell("dpm set-device-owner ${app.packageName}/.lock.AdminReceiver").allOutput
                if ("Success" in reply) Step.Done
                else Step.Failed(reply.lineSequence().firstOrNull { it.isNotBlank() } ?: app.getString(R.string.phone_setup_err_refused))
            }
        }
        result.onSuccess { if (it == Step.Done) finish(app) else set(it) }
        result.onFailure {
            // Not paired yet (or the pairing was forgotten): ask for a code.
            Log.i(TAG, "Not connected", it)
            PairingNotification.show(app)
            set(Step.WaitingForCode)
        }
    }

    /** This phone's own [type] service, or null if none turns up in time. */
    private suspend fun find(app: Context, type: String) =
        withTimeoutOrNull(FIND_TIMEOUT_MS) { AdbDiscovery.find(app, type) }

    private fun finish(app: Context) {
        AdbDiscovery.stop()
        keyFile(app).delete() // Setup is over, so nothing should keep adb access.
        set(Step.Done)
    }

    private fun fail(app: Context, reason: String) {
        PairingNotification.show(app)
        set(Step.Failed(reason))
    }

    private fun set(next: Step) {
        step = next
        main.post { onChange?.invoke() }
    }

    /** Keeps the pairing key between runs, so the phone only asks for a code once. */
    private fun configureKey(app: Context) {
        KadbCert.configure(OkioFilePrivateKeyStore(keyFile(app).toOkioPath()))
    }

    private fun keyFile(app: Context) = File(app.filesDir, "adb-key.pem")

    private fun onWifi(app: Context): Boolean {
        val cm = app.getSystemService(ConnectivityManager::class.java)
        @Suppress("DEPRECATION") // Our own VPN may be the default network, so look at all of them.
        return cm.allNetworks.any { cm.getNetworkCapabilities(it)?.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) == true }
    }

    private fun isOn(app: Context, setting: String) = Settings.Global.getInt(app.contentResolver, setting, 0) == 1
}
