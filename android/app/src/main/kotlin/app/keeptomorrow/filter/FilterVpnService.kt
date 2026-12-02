package app.keeptomorrow.filter

import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import android.net.ProxyInfo
import android.net.VpnService
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.os.ParcelFileDescriptor
import android.system.ErrnoException
import android.system.Os
import android.system.OsConstants
import android.system.StructPollfd
import android.util.Log
import app.keeptomorrow.lock.BypassApps
import app.keeptomorrow.lock.LockState
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import java.io.FileInputStream
import java.io.FileOutputStream
import java.io.IOException
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.Inet6Address
import java.net.InetAddress
import java.util.concurrent.ArrayBlockingQueue
import java.util.concurrent.Executors
import java.util.concurrent.ThreadPoolExecutor
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicInteger
import kotlin.concurrent.thread

/**
 * A local VPN that only carries DNS. The phone's DNS server becomes an address inside the tunnel:
 * blocked names get "no such domain", everything else goes to the real network's DNS. Popular
 * public DNS servers are routed into the tunnel too, so plain DNS to them is filtered and
 * encrypted DNS to them goes nowhere.
 */
class FilterVpnService : VpnService() {

    private val tunnelLock = Any() // Tunnels are opened and swapped one at a time, so the newest stays.
    private var tunnel: ParcelFileDescriptor? = null
    @Volatile private var filter: DnsFilter? = null
    @Volatile private var routedProxies = emptySet<InetAddress>() // The proxies the current tunnel takes in.
    private val generation = AtomicInteger() // Bumped on every stop and restart, so an older worker quits.
    private var worker: Thread? = null
    private var workerGeneration = -1
    private val reloads = Executors.newSingleThreadExecutor()
    private val reloadQueued = AtomicBoolean(false)
    private var reloadWanted = false // Set by a reload request; kept while the first list loads.
    private val upstream = ThreadPoolExecutor(
        4, 8, 30, TimeUnit.SECONDS, ArrayBlockingQueue(256), ThreadPoolExecutor.DiscardOldestPolicy(),
    )
    private val bypassApps = BypassApps(this)
    private val main = Handler(Looper.getMainLooper())
    private val proxies = Proxies(this) { found ->
        blockingProxy.value = found.isNotEmpty()
        main.post { restartTunnel() }
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (intent?.action == ACTION_STOP) {
            if (LockState.load(this).locked) return START_STICKY // Can't be stopped while locked.
            stopFilter()
            stopForeground(STOP_FOREGROUND_REMOVE)
            stopSelf()
            return START_NOT_STICKY
        }
        showNotice()
        if (intent?.action == ACTION_RELOAD) {
            reloadWanted = true
            if (filter != null) {
                scheduleReload()
                return START_STICKY
            }
        }
        val current = generation.get()
        if (worker?.isAlive != true || workerGeneration != current) {
            workerGeneration = current
            worker = thread(name = "dns-filter") { runFilter(current) }
        }
        bypassApps.watch()
        proxies.watch()
        return START_STICKY
    }

    override fun onRevoke() {
        stopFilter()
        super.onRevoke()
    }

    override fun onDestroy() {
        stopFilter()
        bypassApps.stopWatching()
        proxies.stopWatching()
        reloads.shutdownNow()
        upstream.shutdownNow()
        super.onDestroy()
    }

    private fun stopFilter() = synchronized(tunnelLock) { // Waits for a tunnel being opened, so it's closed too.
        generation.incrementAndGet()
        tunnel?.close()
        tunnel = null
        filter = null
        running.value = false
    }

    /** Opens a new tunnel when the proxies changed. Android swaps it in, so filtering doesn't pause. */
    private fun restartTunnel() {
        if (filter == null || proxies.addresses == routedProxies) return // Not running yet, or nothing changed.
        val gen = generation.incrementAndGet()
        workerGeneration = gen
        worker = thread(name = "dns-filter") { runFilter(gen) }
    }

    /** Runs as a foreground service: Android keeps it alive, and the notice can't be swiped away. */
    private fun showNotice() {
        val notice = ProtectionNotice.build(this)
        runCatching {
            if (Build.VERSION.SDK_INT >= 34) {
                startForeground(ProtectionNotice.ID, notice, ServiceInfo.FOREGROUND_SERVICE_TYPE_SYSTEM_EXEMPTED)
            } else {
                startForeground(ProtectionNotice.ID, notice)
            }
        }.onFailure { Log.w(TAG, "No foreground notice", it) } // Filtering matters more than the notice.
    }

    /** Coalesces reloads: changes made while one runs are picked up by the next. */
    private fun scheduleReload() {
        if (!reloadWanted || filter == null) return // None asked for, or the list is still loading.
        reloadWanted = false
        if (!reloadQueued.compareAndSet(false, true)) return
        reloads.execute {
            reloadQueued.set(false)
            filter?.blocklist = loadList()
        }
    }

    private fun loadList(): Blocklist =
        ListLoader.load(this).also { Log.i(TAG, "Loaded ${it.size} blocked domains") }

    private fun runFilter(gen: Int) {
        // Tunnel first: lookups wait (unanswered) while the list loads, instead of slipping past.
        val fd = synchronized(tunnelLock) {
            if (generation.get() != gen) return // A newer tunnel or a stop came first.
            val opened = openTunnel() ?: return
            tunnel?.close() // After a restart: the new tunnel has already replaced it.
            tunnel = opened
            opened
        }
        val current = filter ?: DnsFilter(loadList())
        synchronized(tunnelLock) {
            if (generation.get() != gen) return // The newer tunnel's worker, or the stop, closes this one.
            filter = current
            running.value = true
        }
        main.post {
            scheduleReload() // In case one was asked for while the list loaded.
            restartTunnel() // In case proxies were found while it started.
        }
        val input = FileInputStream(fd.fileDescriptor)
        val output = FileOutputStream(fd.fileDescriptor)
        val ready = StructPollfd().apply {
            this.fd = fd.fileDescriptor
            events = OsConstants.POLLIN.toShort()
        }
        val buf = ByteArray(MTU)
        try {
            while (generation.get() == gen) {
                if (Os.poll(arrayOf(ready), POLL_MS) == 0) continue // Wake up now and then to notice a stop.
                val len = input.read(buf)
                if (len < 0) break
                when (val result = current.handle(buf, len)) {
                    is DnsFilter.Result.Reply -> write(output, result.packet)
                    is DnsFilter.Result.Forward -> forward(output, result.query)
                    DnsFilter.Result.Drop -> Unit
                }
            }
        } catch (_: IOException) {
            // The tunnel was closed.
        } catch (_: ErrnoException) {
            // The tunnel was closed.
        }
        // The tunnel broke while current: don't show "Protected" until the next start opens a new one.
        synchronized(tunnelLock) { if (generation.get() == gen) running.value = false }
    }

    private fun openTunnel(): ParcelFileDescriptor? {
        val builder = Builder()
            .setSession("KeepTomorrow")
            .setBlocking(true)
            .setMetered(false) // Metered only when the network underneath is, so Wi-Fi-only jobs still run.
            .setMtu(MTU)
            .addAddress(TUNNEL_V4, 32)
            .addAddress(TUNNEL_V6, 128)
            .addDnsServer(DNS_V4)
            .addDnsServer(DNS_V6)
            .addRoute(DNS_V4, 32)
            .addRoute(DNS_V6, 128)
            // Apps use the VPN's proxy instead of the Wi-Fi's, which would look names up itself. Ours
            // excludes every host, so they connect directly (nothing listens on its port).
            .setHttpProxy(ProxyInfo.buildDirectProxy("localhost", 1, listOf("*")))
        for (ip in PUBLIC_DNS) builder.addRoute(ip, if (':' in ip) 128 else 32)
        val proxyRoutes = proxies.addresses
        for (ip in proxyRoutes) { // A proxy that can't be routed mustn't take the filter down.
            runCatching { builder.addRoute(ip, if (ip is Inet6Address) 128 else 32) }
                .onFailure { Log.w(TAG, "Proxy not routed", it) }
        }
        return builder.establish()?.also { routedProxies = proxyRoutes } // Skipped ones too, or it would retry forever.
    }

    /** A proxy's name gets "no such domain", so a new address can't skip the routes. The rest goes upstream. */
    private fun forward(output: FileOutputStream, query: UdpPacket) {
        val proxy = Dns.parseQuestion(query.payload)?.takeIf { it.name in proxies.hosts }
        if (proxy != null) return write(output, Packets.reply(query, Dns.nxdomain(query.payload, proxy)))
        upstream.execute { resolve(query.payload)?.let { write(output, Packets.reply(query, it)) } }
    }

    private fun write(output: FileOutputStream, packet: ByteArray) = synchronized(output) {
        try {
            output.write(packet)
        } catch (_: IOException) {
            // The tunnel was closed.
        }
    }

    /** Asks the real network's DNS servers, outside the tunnel. */
    private fun resolve(query: ByteArray): ByteArray? {
        for ((network, server) in upstreamServers()) {
            try {
                DatagramSocket().use { socket ->
                    protect(socket)
                    network?.bindSocket(socket)
                    socket.soTimeout = TIMEOUT_MS
                    socket.send(DatagramPacket(query, query.size, server, 53))
                    val answer = DatagramPacket(ByteArray(4096), 4096)
                    socket.receive(answer)
                    return Dns.capTtls(answer.data.copyOf(answer.length), MAX_TTL_S)
                }
            } catch (_: IOException) {
                // Try the next server.
            }
        }
        return null
    }

    /** Each real network's own DNS servers (Wi-Fi first), then public fallbacks. */
    private fun upstreamServers(): List<Pair<Network?, InetAddress>> {
        val cm = getSystemService(ConnectivityManager::class.java)
        @Suppress("DEPRECATION") // Simplest way to see the networks underneath our own VPN.
        val networks = cm.allNetworks
            .mapNotNull { network -> cm.getNetworkCapabilities(network)?.let { network to it } }
            .filter { (_, caps) ->
                caps.hasCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET) &&
                    !caps.hasTransport(NetworkCapabilities.TRANSPORT_VPN)
            }
            .sortedByDescending { (_, caps) -> !caps.hasTransport(NetworkCapabilities.TRANSPORT_CELLULAR) }
            .map { it.first }
        val own = networks.flatMap { network -> cm.getLinkProperties(network)?.dnsServers.orEmpty().map { network to it } }
        return own + FALLBACK_DNS.map { networks.firstOrNull() to it }
    }

    companion object {
        const val ACTION_STOP = "app.keeptomorrow.STOP_FILTER"
        const val ACTION_RELOAD = "app.keeptomorrow.RELOAD_LISTS"
        private const val TAG = "FilterVpn"
        private const val MTU = 1500
        private const val POLL_MS = 2000
        private const val TIMEOUT_MS = 2000
        private const val MAX_TTL_S = 60L // List and category changes reach cached names within a minute.
        private const val TUNNEL_V4 = "10.111.222.1"
        private const val DNS_V4 = "10.111.222.2"
        private const val TUNNEL_V6 = "fd00:6262:6262::1"
        private const val DNS_V6 = "fd00:6262:6262::2"

        private val running = MutableStateFlow(false)
        private val blockingProxy = MutableStateFlow(false)

        /** True while the filter answers lookups. */
        val active: StateFlow<Boolean> = running.asStateFlow()

        /** True while a network has a proxy set, which the filter blocks. */
        val proxyBlocked: StateFlow<Boolean> = blockingProxy.asStateFlow()

        /** Starts the filter if it isn't running, e.g. after its process died. */
        fun start(context: Context) {
            context.startForegroundService(Intent(context, FilterVpnService::class.java))
        }

        /** Tells the filter to stop (refused while locked) or to reload its lists. */
        fun send(context: Context, action: String) {
            context.startService(Intent(context, FilterVpnService::class.java).setAction(action))
        }

        private val FALLBACK_DNS = listOf("9.9.9.9", "1.1.1.1").map { InetAddress.getByName(it) }

        /** Cloudflare, Google and Quad9 (IPv4 and IPv6), OpenDNS and AdGuard (IPv4). */
        private val PUBLIC_DNS = listOf(
            "1.1.1.1", "1.0.0.1", "2606:4700:4700::1111", "2606:4700:4700::1001",
            "8.8.8.8", "8.8.4.4", "2001:4860:4860::8888", "2001:4860:4860::8844",
            "9.9.9.9", "149.112.112.112", "2620:fe::fe", "2620:fe::9",
            "208.67.222.222", "208.67.220.220",
            "94.140.14.14", "94.140.15.15",
        )
    }
}
