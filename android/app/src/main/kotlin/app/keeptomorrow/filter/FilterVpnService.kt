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
import android.os.SystemClock
import android.os.UserManager
import android.system.ErrnoException
import android.system.Os
import android.system.OsConstants
import android.system.StructPollfd
import android.util.Log
import app.keeptomorrow.alerts.OffTime
import app.keeptomorrow.lock.BypassApps
import app.keeptomorrow.lock.LockState
import app.keeptomorrow.lock.Policies
import app.keeptomorrow.lock.ReapplyJob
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
import java.net.InetSocketAddress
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
 * encrypted DNS to them goes nowhere. Calling services ([PhoneServices]) and curated banking,
 * payment and eID apps ([BankingApps]) stay outside the tunnel.
 */
class FilterVpnService : VpnService() {

    private val tunnelLock = Any() // Tunnels are opened and swapped one at a time, so the newest stays.
    private var tunnel: ParcelFileDescriptor? = null
    @Volatile private var filter: DnsFilter? = null
    @Volatile private var routedProxies = emptySet<InetAddress>() // The proxies the current tunnel takes in.
    @Volatile private var proxyOverride = false // Whether the current tunnel sets its own proxy.
    @Volatile private var directBootLoad = false // Reloads user updates/categories once the phone unlocks.
    private val generation = AtomicInteger() // Bumped on every stop and restart, so an older worker quits.
    private var worker: Thread? = null
    private var workerGeneration = -1
    private val reloads = Executors.newSingleThreadExecutor()
    private val reloadQueued = AtomicBoolean(false)
    private var reloadWanted = false // Set by a reload request; kept while the first list loads.
    private val upstream = ThreadPoolExecutor(
        16, 32, 30, TimeUnit.SECONDS, ArrayBlockingQueue(256), ThreadPoolExecutor.DiscardOldestPolicy(),
    ).apply { allowCoreThreadTimeOut(true) }
    private val tcpWorkers = TcpDnsUpstream.newWorkerPool()
    private val bypassApps = BypassApps(this) { pkg ->
        if (pkg in EXCLUDED_APPS) main.post { restartTunnel(force = true) }
    }
    private val main = Handler(Looper.getMainLooper())
    private val networkRevision = AtomicInteger()
    private val proxies = Proxies(
        this,
        networkChanged = { networkRevision.incrementAndGet() },
        onPrivateDnsChange = { privateDns.value = it },
    ) { found ->
        blockingProxy.value = found.isNotEmpty()
        main.post { restartTunnel() }
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (intent?.action == ACTION_STOP) {
            if (!isUserUnlocked() || LockState.load(this).locked) return START_STICKY // Can't be stopped while locked.
            stopFilter()
            stopForeground(STOP_FOREGROUND_REMOVE)
            stopSelf()
            return START_NOT_STICKY
        }
        showNotice()
        if (intent?.action == ACTION_RELOAD || (directBootLoad && isUserUnlocked())) {
            reloadWanted = true
            if (filter != null) scheduleReload()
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
        if (isLockedSafely()) {
            OffTime.stopped(this) // Another VPN took over, or it was switched off.
            ReapplyJob.soon(this)
        }
        super.onRevoke()
    }

    override fun onDestroy() {
        stopFilter()
        privateDns.value = null
        bypassApps.stopWatching()
        proxies.stopWatching()
        reloads.shutdownNow()
        upstream.shutdownNow()
        tcpWorkers.shutdownNow()
        super.onDestroy()
    }

    private fun stopFilter() = synchronized(tunnelLock) { // Waits for a tunnel being opened, so it's closed too.
        generation.incrementAndGet()
        tunnel?.close()
        tunnel = null
        filter = null
        running.value = false
    }

    /** Opens a new tunnel when proxies or excluded apps changed. Android swaps it in without pausing filtering. */
    private fun restartTunnel(force: Boolean = false) {
        val same = !force && proxies.addresses == routedProxies && proxies.hosts.isNotEmpty() == proxyOverride
        if (filter == null || same) return // Not running yet, or nothing changed.
        val gen = generation.incrementAndGet()
        workerGeneration = gen
        worker = thread(name = "dns-filter") { runFilter(gen) }
    }

    /** Runs as a foreground service: Android keeps it alive, and the notice can't be swiped away. */
    private fun showNotice() {
        ProtectionNotice.clearStopped(this)
        val notice = ProtectionNotice.build(this)
        runCatching {
            if (Build.VERSION.SDK_INT >= 34) {
                val type = if (Policies.isOwner(this)) ServiceInfo.FOREGROUND_SERVICE_TYPE_SYSTEM_EXEMPTED
                else ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE
                startForeground(ProtectionNotice.ID, notice, type)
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

    private fun loadList(): Blocklist {
        val unlocked = isUserUnlocked()
        directBootLoad = !unlocked
        return ListLoader.load(this, includeUserData = unlocked)
            .also { Log.i(TAG, "Loaded ${it.size} blocked domains") }
    }

    private fun runFilter(gen: Int) {
        try {
            runTunnel(gen)
        } catch (_: IOException) {
            // The tunnel was closed.
        } catch (_: ErrnoException) {
            // The tunnel was closed.
        } catch (e: RuntimeException) {
            Log.e(TAG, "DNS filter stopped", e)
        } finally {
            val unexpected = synchronized(tunnelLock) {
                if (generation.get() != gen) false
                else {
                    tunnel?.close()
                    tunnel = null
                    running.value = false
                    true
                }
            }
            if (unexpected && isLockedSafely()) {
                Log.w(TAG, "DNS filter ended while locked; scheduling reconnect")
                ReapplyJob.soon(this)
            }
        }
    }

    private fun markActive(gen: Int, active: Boolean) = synchronized(tunnelLock) {
        if (generation.get() != gen) return@synchronized
        running.value = active
        if (active && isUserUnlocked()) OffTime.running(this) // Before the first unlock its file can't be read.
    }

    private fun isUserUnlocked(): Boolean =
        getSystemService(UserManager::class.java)?.isUserUnlocked != false

    private fun isLockedSafely(): Boolean =
        isUserUnlocked() && runCatching { LockState.load(this).locked }.getOrDefault(false)

    /** Retries brief boot-time races where establish() returns null even though VPN consent is granted. */
    private fun openTunnelFor(gen: Int): ParcelFileDescriptor? {
        for (attempt in 0..3) {
            val opened = synchronized(tunnelLock) {
                if (generation.get() != gen) return null // A newer tunnel or a stop came first.
                val fd = openTunnel() ?: return@synchronized null
                tunnel?.close() // After a restart: the new tunnel has already replaced it.
                tunnel = fd
                fd
            }
            if (opened != null) return opened
            if (VpnService.prepare(this) != null || attempt == 3) return null
            try {
                Thread.sleep((attempt + 1) * 1000L)
            } catch (_: InterruptedException) {
                return null
            }
        }
        return null
    }

    private fun runTunnel(gen: Int) {
        // Tunnel first: lookups wait (unanswered) while the list loads, instead of slipping past.
        val fd = openTunnelFor(gen) ?: return
        val current = filter ?: DnsFilter(loadList()) { proxies.hosts }
        synchronized(tunnelLock) {
            if (generation.get() != gen) return // The newer tunnel's worker, or the stop, closes this one.
            filter = current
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
        val failure = try {
            while (generation.get() == gen) {
                serveNetwork(gen, networkRevision.get(), current, input, output, ready)
            }
            return
        } catch (e: LinkageError) {
            e
        } catch (e: RuntimeException) {
            e
        }
        Log.e(TAG, "TCP DNS unavailable; keeping UDP filtering active", failure)
        markActive(gen, false)
        pump(gen, null, current, input, output, ready) { _, _ -> POLL_MS }
    }

    private fun serveNetwork(
        gen: Int, network: Int, filter: DnsFilter, input: FileInputStream, output: FileOutputStream, ready: StructPollfd,
    ) {
        val replies = ArrayDeque<Pair<Long, ByteArray?>>()
        TcpDnsUpstream(tcpWorkers, ::tcpResolvers).use { upstream ->
            TcpDnsEndpoint(DNS_DESTINATIONS, { write(output, it) }, { token, query ->
                when (val decision = filter.decide(query)) {
                    is DnsFilter.Decision.Reply -> replies.add(token to decision.payload)
                    DnsFilter.Decision.Drop -> replies.add(token to null)
                    DnsFilter.Decision.Forward -> if (!upstream.submit(token, query)) replies.add(token to null)
                }
            }).use { tcp ->
                markActive(gen, true)
                pump(gen, network, filter, input, output, ready) { packet, len ->
                    var wait = tcp.tick(packet, len, SystemClock.elapsedRealtime()).coerceIn(0, POLL_MS)
                    upstream.collect { token, payload -> replies.add(token to payload) }
                    if (replies.isNotEmpty()) wait = 0 // Let the stack send the answers immediately.
                    while (replies.isNotEmpty()) {
                        val (token, payload) = replies.removeFirst()
                        tcp.answer(token, payload)
                    }
                    if (upstream.pending) minOf(wait, 25) else wait
                }
            }
        }
    }

    private fun pump(
        gen: Int, network: Int?, filter: DnsFilter, input: FileInputStream, output: FileOutputStream, ready: StructPollfd,
        tick: (ByteArray?, Int) -> Int,
    ) {
        val buf = ByteArray(MTU)
        val poll = arrayOf(ready)
        var len = 0
        while (generation.get() == gen && (network == null || networkRevision.get() == network)) {
            val wait = tick(if (len > 0) buf else null, len)
            len = 0
            val polled = try {
                Os.poll(poll, wait)
            } catch (e: ErrnoException) {
                if (e.errno == OsConstants.EINTR) continue
                throw e
            }
            if (polled == 0) continue
            val size = input.read(buf)
            if (size < 0) throw IOException("Tunnel closed")
            when (val result = filter.handle(buf, size)) {
                is DnsFilter.Result.Reply -> write(output, result.packet)
                is DnsFilter.Result.Forward -> forward(output, result.query)
                DnsFilter.Result.Drop -> len = size // The TCP endpoint accepts only its DNS destinations on port 53.
            }
        }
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
        for (ip in PUBLIC_DNS) builder.addRoute(ip, if (':' in ip) 128 else 32)
        // Check installed status ourselves: AOSP's VpnService.Builder.verifyApp() ignores null from
        // IPackageManager, so passing uninstalled packages makes disallowedApplications identical
        // across restarts and stops Vpn.java from refreshing UIDs when a listed app is installed.
        for (app in EXCLUDED_APPS) {
            if (runCatching { packageManager.getApplicationInfo(app, 0) }.isSuccess) {
                runCatching { builder.addDisallowedApplication(app) }
            }
        }
        val proxyRoutes = proxies.addresses
        for (ip in proxyRoutes) { // A proxy that can't be routed mustn't take the filter down.
            runCatching { builder.addRoute(ip, if (ip is Inet6Address) 128 else 32) }
                .onFailure { Log.w(TAG, "Proxy not routed", it) }
        }
        // While a network has a proxy, apps use the VPN's instead, as the network's would look names
        // up itself. Ours excludes every host, so they connect directly (nothing listens on its port).
        // Only then: some apps treat any proxy as a risk, or ignore the exclusions and can't connect.
        val override = proxies.hosts.isNotEmpty()
        if (override) builder.setHttpProxy(ProxyInfo.buildDirectProxy("localhost", 1, listOf("*")))
        return builder.establish()?.also { // Skipped routes count too, or it would retry forever.
            routedProxies = proxyRoutes
            proxyOverride = override
        }
    }

    private fun forward(output: FileOutputStream, query: UdpPacket) {
        val limit = MTU - (if (query.src.size == 16) 40 else 20) - 8
        upstream.execute { resolve(query.payload, limit)?.let { write(output, Packets.reply(query, it)) } }
    }

    private fun write(output: FileOutputStream, packet: ByteArray) = synchronized(output) {
        try {
            output.write(packet)
        } catch (_: IOException) {
            // The tunnel was closed.
        }
    }

    /** Asks the real network's DNS servers, outside the tunnel. */
    private fun resolve(query: ByteArray, limit: Int): ByteArray? {
        for ((network, server) in upstreamServers()) {
            try {
                DatagramSocket().use { socket ->
                    if (!protect(socket)) throw IOException("DNS socket could not leave the tunnel")
                    network?.bindSocket(socket)
                    socket.connect(server, 53)
                    socket.soTimeout = TIMEOUT_MS
                    socket.send(DatagramPacket(query, query.size, server, 53))
                    val answer = DatagramPacket(ByteArray(limit + 1), limit + 1)
                    socket.receive(answer)
                    Dns.upstreamAnswer(query, answer.data.copyOf(answer.length), limit)?.let { return it }
                }
            } catch (_: IOException) {
                // Try the next server.
            }
        }
        return null
    }

    private fun tcpResolvers(): List<TcpResolver> = upstreamServers().map { (network, ip) ->
        TcpResolver(InetSocketAddress(ip, 53)) { socket ->
            if (!protect(socket)) throw IOException("DNS socket could not leave the tunnel")
            network?.bindSocket(socket)
        }
    }

    /** Each real network's own DNS servers (validated first, Wi-Fi ahead of cellular), then public fallbacks. */
    private fun upstreamServers(): List<Pair<Network?, InetAddress>> {
        val cm = getSystemService(ConnectivityManager::class.java)
        @Suppress("DEPRECATION") // Simplest way to see the networks underneath our own VPN.
        val networks = cm.allNetworks.mapNotNull { network ->
            val caps = cm.getNetworkCapabilities(network) ?: return@mapNotNull null
            if (!caps.hasCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET) ||
                caps.hasTransport(NetworkCapabilities.TRANSPORT_VPN)
            ) return@mapNotNull null
            NetworkDns(
                network = network,
                validated = caps.hasCapability(NetworkCapabilities.NET_CAPABILITY_VALIDATED),
                cellular = caps.hasTransport(NetworkCapabilities.TRANSPORT_CELLULAR),
                dnsServers = cm.getLinkProperties(network)?.dnsServers.orEmpty(),
            )
        }
        return rankUpstreamServers(networks)
    }

    internal data class NetworkDns<T>(
        val network: T,
        val validated: Boolean,
        val cellular: Boolean,
        val dnsServers: List<InetAddress>,
    )

    companion object {
        const val ACTION_STOP = "app.keeptomorrow.STOP_FILTER"
        const val ACTION_RELOAD = "app.keeptomorrow.RELOAD_LISTS"
        private const val TAG = "FilterVpn"
        private const val MTU = 1500
        private const val POLL_MS = 2000
        private const val TIMEOUT_MS = 2000
        private const val TUNNEL_V4 = "10.111.222.1"
        private const val DNS_V4 = "10.111.222.2"
        private const val TUNNEL_V6 = "fd00:6262:6262::1"
        private const val DNS_V6 = "fd00:6262:6262::2"

        private val running = MutableStateFlow(false)
        private val blockingProxy = MutableStateFlow(false)
        private val privateDns = MutableStateFlow<String?>(null)

        /** True while the filter answers lookups. */
        val active: StateFlow<Boolean> = running.asStateFlow()

        /** True while a network has a proxy set, which the filter blocks. */
        val proxyBlocked: StateFlow<Boolean> = blockingProxy.asStateFlow()

        /** Custom Private DNS hostname on an active network, if set (null for Off or Automatic). */
        val privateDnsHost: StateFlow<String?> = privateDns.asStateFlow()

        /** Starts the filter if it isn't running, e.g. after its process died. */
        fun start(context: Context) {
            context.startForegroundService(Intent(context, FilterVpnService::class.java))
        }

        /** Tells the filter to stop (refused while locked) or to reload its lists. */
        fun send(context: Context, action: String) {
            context.startService(Intent(context, FilterVpnService::class.java).setAction(action))
        }

        internal val EXCLUDED_APPS: Set<String> by lazy {
            (PhoneServices.PACKAGES + BankingApps.PACKAGES).toSet()
        }

        private val FALLBACK_DNS_V4 = listOf("9.9.9.9", "1.1.1.1").map { InetAddress.getByName(it) }
        private val FALLBACK_DNS_V6 = listOf("2620:fe::fe", "2606:4700:4700::1111").map { InetAddress.getByName(it) }

        /** Orders real networks (validated first, Wi-Fi ahead of cellular) and appends matching IPv4/IPv6 fallbacks. */
        internal fun <T> rankUpstreamServers(
            networks: List<NetworkDns<T>>,
            fallbacksV4: List<InetAddress> = FALLBACK_DNS_V4,
            fallbacksV6: List<InetAddress> = FALLBACK_DNS_V6,
        ): List<Pair<T?, InetAddress>> {
            val ranked = networks.sortedWith(
                compareByDescending<NetworkDns<T>> { it.validated }.thenBy { it.cellular },
            )
            val own = ranked.flatMap { n -> n.dnsServers.distinct().map { n.network to it } }
            val primary = ranked.firstOrNull()
            val v6Only = primary != null && primary.dnsServers.isNotEmpty() && primary.dnsServers.all { it is Inet6Address }
            val fallbacks = if (v6Only) fallbacksV6 + fallbacksV4 else fallbacksV4 + fallbacksV6
            return own + fallbacks.map { primary?.network to it }
        }

        /** Cloudflare, Google and Quad9 (IPv4 and IPv6), OpenDNS and AdGuard (IPv4). */
        private val PUBLIC_DNS = listOf(
            "1.1.1.1", "1.0.0.1", "2606:4700:4700::1111", "2606:4700:4700::1001",
            "8.8.8.8", "8.8.4.4", "2001:4860:4860::8888", "2001:4860:4860::8844",
            "9.9.9.9", "149.112.112.112", "2620:fe::fe", "2620:fe::9",
            "208.67.222.222", "208.67.220.220",
            "94.140.14.14", "94.140.15.15",
        )
        private val DNS_DESTINATIONS = (PUBLIC_DNS + listOf(DNS_V4, DNS_V6)).toTypedArray()
    }
}
