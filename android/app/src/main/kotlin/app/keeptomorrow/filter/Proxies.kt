package app.keeptomorrow.filter

import android.content.Context
import android.net.ConnectivityManager
import android.net.LinkProperties
import android.net.Network
import android.net.NetworkCapabilities
import android.net.NetworkRequest
import java.net.InetAddress
import java.util.concurrent.Executors

/**
 * HTTP proxies set for the phone's networks (Wi-Fi settings allow one). Apps send requests to a
 * proxy with the site's name and the proxy looks it up itself, so the lookup skips our filter.
 * The filter routes each proxy's address into its tunnel, where only DNS gets through, and answers
 * lookups of its name with "no such domain": apps then fall back to direct connections, which are
 * filtered. An auto-config (PAC) proxy is blocked by its script's server, so the script can't load.
 */
class Proxies(
    private val context: Context,
    private val networkChanged: () -> Unit,
    private val onPrivateDnsChange: (String?) -> Unit = {},
    private val onChange: (Set<InetAddress>) -> Unit,
) {
    private val cm by lazy { context.getSystemService(ConnectivityManager::class.java) } // Not before the service is set up.
    private val worker = Executors.newSingleThreadExecutor()
    private var watching = false

    /** The addresses of every proxy set for a network outside our tunnel, if a VPN can route them. */
    @Volatile var addresses: Set<InetAddress> = emptySet()
        private set

    /** Their names, which the filter doesn't look up for apps: a proxy's address may change. */
    @Volatile var hosts: Set<String> = emptySet()
        private set

    /** Custom Private DNS hostname on an active non-VPN network, if set (null for Off or Automatic). */
    @Volatile var privateDnsHost: String? = null
        private set

    private val callback = object : ConnectivityManager.NetworkCallback() {
        override fun onLinkPropertiesChanged(network: Network, properties: LinkProperties) {
            networkChanged()
            check()
        }

        override fun onLost(network: Network) {
            networkChanged()
            check()
        }
    }

    fun watch() {
        if (watching) return
        watching = true
        val request = NetworkRequest.Builder().addCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET).build()
        cm.registerNetworkCallback(request, callback) // Only networks outside VPNs, by default.
        check()
    }

    fun stopWatching() {
        if (watching) runCatching { cm.unregisterNetworkCallback(callback) }
        worker.shutdownNow()
    }

    private fun check() {
        runCatching { // Refused once stopped.
            worker.execute {
                val dnsHost = findPrivateDnsHost()
                if (dnsHost != privateDnsHost) {
                    privateDnsHost = dnsHost
                    onPrivateDnsChange(dnsHost)
                }
                val found = find()
                val names = found.map { it.second }.toSet()
                val renamed = names != hosts // The tunnel sets its own proxy while there are any.
                hosts = names // Before the slow lookups, so apps can't get an address meanwhile.
                val now = found.flatMap { (network, host) -> // Looked up outside our tunnel.
                    runCatching { network.getAllByName(host).filter { routable(it) } }.getOrDefault(emptyList())
                }.toSet()
                if (now != addresses || renamed) {
                    addresses = now
                    onChange(now)
                }
            }
        }
    }

    /** Custom Private DNS hostname set in Android Settings on a non-VPN network, if any. */
    @Suppress("DEPRECATION")
    private fun findPrivateDnsHost(): String? = cm.allNetworks.firstNotNullOfOrNull { network ->
        val vpn = cm.getNetworkCapabilities(network)?.hasTransport(NetworkCapabilities.TRANSPORT_VPN) != false
        if (vpn) null else cm.getLinkProperties(network)?.privateDnsServerName?.takeIf { it.isNotBlank() }
    }

    /** Each network outside our tunnel that has a proxy, with the proxy's name. */
    @Suppress("DEPRECATION") // Simplest way to see the networks underneath our own VPN.
    private fun find(): List<Pair<Network, String>> = cm.allNetworks.mapNotNull { network ->
        val vpn = cm.getNetworkCapabilities(network)?.hasTransport(NetworkCapabilities.TRANSPORT_VPN) != false
        val proxy = cm.getLinkProperties(network)?.httpProxy
        val host = proxy?.pacFileUrl?.host ?: proxy?.host // A PAC proxy's own host is always "localhost".
        if (vpn || host.isNullOrEmpty()) null else network to host.lowercase()
    }

    companion object {
        /** Whether a VPN can take [ip] in: not the phone itself (Android refuses loopback routes). */
        internal fun routable(ip: InetAddress) = !(ip.isLoopbackAddress || ip.isAnyLocalAddress)
    }
}
