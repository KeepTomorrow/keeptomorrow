package app.keeptomorrow.setup

import android.content.Context
import android.net.nsd.NsdManager
import android.net.nsd.NsdServiceInfo
import android.os.Build
import android.util.Log
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.withTimeoutOrNull
import java.net.Inet4Address
import java.net.InetAddress
import java.net.NetworkInterface
import kotlin.coroutines.resume
import kotlin.coroutines.resumeWithException

/**
 * Finds the phone's own Wireless debugging over mDNS.
 *
 * Searches keep running until [stop]: Android 13 shuts down the shared mDNS daemon 10 s after the last
 * search ends, and that drops Wireless debugging's announcement until it's switched off and on again.
 * If the app's process dies mid-setup, its searches end too, and the user is asked to do just that.
 * Android 11 to 13 also resolve only one service at a time per NsdManager and refuse the others as
 * "already active", so services are resolved one after another.
 */
object AdbDiscovery {
    const val CONNECT = "_adb-tls-connect._tcp"
    const val PAIRING = "_adb-tls-pairing._tcp"
    private const val TAG = "AdbDiscovery"
    private const val RETRY_MS = 200L
    private const val RESOLVE_TIMEOUT_MS = 3_000L

    class Endpoint(val host: String, val port: Int)

    internal class ResolveFailed(code: Int) : Exception("mDNS resolve failed: $code") {
        val busy = code == NsdManager.FAILURE_ALREADY_ACTIVE
    }

    private val searches = mutableMapOf<String, Search>() // By service type.

    /** Resolves services. Replaced when a resolve we gave up on keeps its one slot. */
    @Volatile
    private var resolver: NsdManager? = null

    /** This phone's own service of [type], the newest first. Waits until there is one; cancel it to give up. */
    suspend fun find(context: Context, type: String): Endpoint {
        val app = context.applicationContext
        return firstEndpoint(search(app, type).services) { service ->
            val resolved = resolve(app, service)
            addresses(resolved).sortedBy { it !is Inet4Address }.firstNotNullOfOrNull { ownAddress(it) } // IPv4 first.
                ?.hostAddress?.let { Endpoint(it, resolved.port) }
        }
    }

    /** Starts every search afresh. Each new one starts before the old one stops, so the daemon stays up. */
    @Synchronized
    fun restart(context: Context) {
        searches.replaceAll { type, old -> Search(context.applicationContext, type).also { old.stop() } }
    }

    /** Ends all searches. Call it once setup is over. */
    @Synchronized
    fun stop() {
        searches.values.forEach { it.stop() }
        searches.clear()
    }

    @Synchronized
    private fun search(app: Context, type: String) = searches.getOrPut(type) { Search(app, type) }

    /** The services a search sees now, the newest first. One found again counts as new: its port may have changed. */
    internal class Services<S> {
        class Entry<S>(val name: String, val service: S) // Compared by identity: a service found again is a new entry.

        val seen = MutableStateFlow(emptyList<Entry<S>>())

        fun found(name: String, service: S) =
            seen.update { list -> listOf(Entry(name, service)) + list.filter { it.name != name } }

        fun lost(name: String) = seen.update { list -> list.filter { it.name != name } }
    }

    /**
     * Resolves the [services] one at a time, the newest first, and returns the first endpoint [endpointOf]
     * gives, waiting for more services if none does. A service that doesn't answer in time (gone, or
     * another phone's) is skipped until it's found again. A resolve refused as busy is tried again shortly.
     */
    internal suspend fun <S, E : Any> firstEndpoint(services: Services<S>, endpointOf: suspend (S) -> E?): E {
        val tried = mutableSetOf<Services.Entry<S>>()
        while (true) {
            val next = services.seen.first { list -> list.any { it !in tried } }.first { it !in tried }
            tried += next
            endpointOrNull(next.service, endpointOf)?.let { return it }
        }
    }

    private suspend fun <S, E : Any> endpointOrNull(service: S, endpointOf: suspend (S) -> E?): E? {
        while (true) {
            try {
                return withTimeoutOrNull(RESOLVE_TIMEOUT_MS) { endpointOf(service) }
            } catch (e: ResolveFailed) {
                if (!e.busy) return null
                delay(RETRY_MS)
            }
        }
    }

    /**
     * This phone's own copy of [address], or null if it's another device's. Below Android 14, mDNS gives
     * a link-local address without its network interface, which connecting needs and our copy has.
     */
    internal fun ownAddress(address: InetAddress, local: Sequence<InetAddress> = localAddresses()): InetAddress? =
        if (address.isLoopbackAddress) address else local.firstOrNull { it == address } // equals() ignores the interface.

    private fun localAddresses() =
        NetworkInterface.getNetworkInterfaces().asSequence().flatMap { it.inetAddresses.asSequence() }

    /** One running discovery of [type], with the services it sees. */
    private class Search(app: Context, type: String) {
        val services = Services<NsdServiceInfo>()
        private val nsd = app.getSystemService(NsdManager::class.java)
        private val listener = object : NsdManager.DiscoveryListener {
            override fun onServiceFound(service: NsdServiceInfo) = services.found(service.serviceName, service)
            override fun onServiceLost(service: NsdServiceInfo) = services.lost(service.serviceName)
            override fun onStartDiscoveryFailed(type: String, code: Int) { Log.w(TAG, "Searching for $type failed: $code") }
            override fun onDiscoveryStarted(type: String) {}
            override fun onDiscoveryStopped(type: String) {}
            override fun onStopDiscoveryFailed(type: String, code: Int) {}
        }

        init {
            nsd.discoverServices(type, NsdManager.PROTOCOL_DNS_SD, listener)
        }

        fun stop() {
            runCatching { nsd.stopServiceDiscovery(listener) } // Throws if it never started.
        }
    }

    private suspend fun resolve(context: Context, service: NsdServiceInfo): NsdServiceInfo {
        val nsd = resolver ?: newClient(context).also { resolver = it }
        return suspendCancellableCoroutine { done ->
            val listener = object : NsdManager.ResolveListener {
                override fun onServiceResolved(info: NsdServiceInfo) = done.resume(info)
                override fun onResolveFailed(info: NsdServiceInfo, code: Int) {
                    Log.i(TAG, "Resolving ${info.serviceName} failed: $code")
                    val failed = ResolveFailed(code)
                    if (failed.busy) drop(nsd) // One we gave up on still holds the slot.
                    done.resumeWithException(failed)
                }
            }
            // Given up on: stop it. Below Android 14 it can't be stopped and keeps the slot for good.
            done.invokeOnCancellation {
                if (Build.VERSION.SDK_INT >= 34) runCatching { nsd.stopServiceResolution(listener) } else drop(nsd)
            }
            @Suppress("DEPRECATION") // Its replacement needs Android 14.
            nsd.resolveService(service, listener)
        }
    }

    private fun drop(nsd: NsdManager) {
        if (resolver === nsd) resolver = null
    }

    /** Each new context has its own NsdManager, which the system treats as a separate client. */
    private fun newClient(context: Context): NsdManager =
        context.createConfigurationContext(context.resources.configuration).getSystemService(NsdManager::class.java)

    @Suppress("DEPRECATION") // hostAddresses needs Android 14.
    private fun addresses(service: NsdServiceInfo): List<InetAddress> =
        if (Build.VERSION.SDK_INT >= 34) service.hostAddresses else listOfNotNull(service.host)
}
