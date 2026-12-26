import Foundation
import KeepTomorrowCore
import Network
import NetworkExtension

/// Local DNS-only VPN extension for iOS, iPadOS and macOS (IPv4 + IPv6 UDP DNS).
/// Routes only DNS queries (and popular public DNS resolver IPs) into the tunnel, answers
/// blocked domains with NXDOMAIN using memory-mapped `.ktidx` indexes, and forwards allowed
/// queries to Quad9 with timeout and IPv4/IPv6 failover.
final class PacketTunnelProvider: NEPacketTunnelProvider {
    private static let defaultAppGroup = "group.app.keeptomorrow"
    private static let tunnelV4 = "10.111.222.1"
    private static let dnsV4 = "10.111.222.2"
    private static let tunnelV6 = "fd00:6262:6262::1"
    private static let dnsV6 = "fd00:6262:6262::2"

    /// Cloudflare, Google, Quad9, OpenDNS and AdGuard IPs (same as Android and Windows) so apps cannot bypass via hardcoded DNS/DoH/DoT.
    private static let publicDnsV4 = [
        "1.1.1.1", "1.0.0.1", "8.8.8.8", "8.8.4.4",
        "9.9.9.9", "149.112.112.112", "208.67.222.222", "208.67.220.220",
        "94.140.14.14", "94.140.15.15",
    ]
    private static let publicDnsV6 = [
        "2606:4700:4700::1111", "2606:4700:4700::1001",
        "2001:4860:4860::8888", "2001:4860:4860::8844",
        "2620:fe::fe", "2620:fe::9",
    ]

    private static let upstreamsV4: [Network.NWEndpoint.Host] = [
        Network.NWEndpoint.Host("9.9.9.9"),
        Network.NWEndpoint.Host("149.112.112.112"),
        Network.NWEndpoint.Host("2620:fe::fe"),
    ]
    private static let upstreamsV6: [Network.NWEndpoint.Host] = [
        Network.NWEndpoint.Host("2620:fe::fe"),
        Network.NWEndpoint.Host("9.9.9.9"),
        Network.NWEndpoint.Host("149.112.112.112"),
    ]
    private static let upstreamPort = Network.NWEndpoint.Port(integerLiteral: 53)
    private static let firefoxDohCanary = "use-application-dns.net"
    private static let queryTimeoutSeconds: TimeInterval = 3.0
    private static let maxInFlightQueries = 64

    private let queue = DispatchQueue(label: "app.keeptomorrow.dnsfilter")
    private var blocklist = Blocklist()
    private var running = false
    private var inFlight = 0

    private var appGroup: String {
        if let value = Bundle.main.object(forInfoDictionaryKey: "KTAppGroup") as? String,
           !value.isEmpty, !value.contains("$(") {
            return value
        }
        return Self.defaultAppGroup
    }

    override func startTunnel(options: [String: NSObject]? = nil, completionHandler: @escaping (Error?) -> Void) {
        queue.async { [weak self] in
            guard let self else {
                completionHandler(nil)
                return
            }
            self.blocklist = self.loadBlocklists()

            let settings = NEPacketTunnelNetworkSettings(tunnelRemoteAddress: Self.dnsV4)
            let ipv4 = NEIPv4Settings(addresses: [Self.tunnelV4], subnetMasks: ["255.255.255.255"])
            ipv4.includedRoutes = ([Self.dnsV4] + Self.publicDnsV4).map {
                NEIPv4Route(destinationAddress: $0, subnetMask: "255.255.255.255")
            }
            settings.ipv4Settings = ipv4

            let ipv6 = NEIPv6Settings(addresses: [Self.tunnelV6], networkPrefixLengths: [128])
            ipv6.includedRoutes = ([Self.dnsV6] + Self.publicDnsV6).map {
                NEIPv6Route(destinationAddress: $0, networkPrefixLength: 128)
            }
            settings.ipv6Settings = ipv6

            let dns = NEDNSSettings(servers: [Self.dnsV4, Self.dnsV6])
            dns.matchDomains = [""] // Intercept all DNS queries on the device.
            settings.dnsSettings = dns
            settings.mtu = 1500

            self.setTunnelNetworkSettings(settings) { [weak self] error in
                guard let self else {
                    completionHandler(error)
                    return
                }
                if let error {
                    completionHandler(error)
                    return
                }
                self.queue.async {
                    self.running = true
                    self.readPackets()
                    completionHandler(nil)
                }
            }
        }
    }

    override func stopTunnel(with reason: NEProviderStopReason, completionHandler: @escaping () -> Void) {
        queue.async { [weak self] in
            self?.running = false
            self?.blocklist = Blocklist()
            completionHandler()
        }
    }

    /// Hot-reloads blocklists and enabled categories without dropping the VPN tunnel.
    override func handleAppMessage(_ messageData: Data, completionHandler: ((Data?) -> Void)?) {
        if String(data: messageData, encoding: .utf8) == "reload" {
            queue.async { [weak self] in
                guard let self else {
                    completionHandler?(nil)
                    return
                }
                self.blocklist = self.loadBlocklists()
                completionHandler?(Data("ok".utf8))
            }
            return
        }
        completionHandler?(nil)
    }

    private func readPackets() {
        packetFlow.readPackets { [weak self] packets, protocols in
            guard let self else { return }
            self.queue.async {
                guard self.running else { return }
                for (packet, proto) in zip(packets, protocols) {
                    switch proto.intValue {
                    case Int(AF_INET): self.handleIPv4(packet)
                    case Int(AF_INET6): self.handleIPv6(packet)
                    default: break
                    }
                }
                self.readPackets()
            }
        }
    }

    private func handleIPv4(_ packet: Data) {
        guard packet.count >= 28 else { return }
        let version = packet[0] >> 4
        let ihl = Int(packet[0] & 0x0F) * 4
        guard version == 4, ihl >= 20, packet.count >= ihl + 8, packet[9] == 17 else { return }
        let dstPort = (UInt16(packet[ihl + 2]) << 8) | UInt16(packet[ihl + 3])
        guard dstPort == 53 else { return }
        let dnsQuery = Data(packet[(ihl + 8)...])
        guard let name = Dns.queryName(from: dnsQuery) else { return }

        if shouldBlock(name) {
            if let nx = Dns.nxdomain(for: dnsQuery), let response = buildIPv4UdpReply(request: packet, ihl: ihl, payload: nx) {
                packetFlow.writePackets([response], withProtocols: [NSNumber(value: AF_INET)])
            }
            return
        }

        forwardDns(dnsQuery, upstreams: Self.upstreamsV4) { [weak self] reply in
            guard let self, self.running, let reply,
                  let wrapped = self.buildIPv4UdpReply(request: packet, ihl: ihl, payload: reply) else { return }
            self.packetFlow.writePackets([wrapped], withProtocols: [NSNumber(value: AF_INET)])
        }
    }

    private func handleIPv6(_ packet: Data) {
        guard packet.count >= 48 else { return }
        let version = packet[0] >> 4
        guard version == 6, packet[6] == 17 else { return } // Fixed 40-byte IPv6 header + UDP next header.
        let dstPort = (UInt16(packet[42]) << 8) | UInt16(packet[43])
        guard dstPort == 53 else { return }
        let dnsQuery = Data(packet[48...])
        guard let name = Dns.queryName(from: dnsQuery) else { return }

        if shouldBlock(name) {
            if let nx = Dns.nxdomain(for: dnsQuery), let response = buildIPv6UdpReply(request: packet, payload: nx) {
                packetFlow.writePackets([response], withProtocols: [NSNumber(value: AF_INET6)])
            }
            return
        }

        forwardDns(dnsQuery, upstreams: Self.upstreamsV6) { [weak self] reply in
            guard let self, self.running, let reply,
                  let wrapped = self.buildIPv6UdpReply(request: packet, payload: reply) else { return }
            self.packetFlow.writePackets([wrapped], withProtocols: [NSNumber(value: AF_INET6)])
        }
    }

    private func shouldBlock(_ name: String) -> Bool {
        let normalized = name.lowercased().trimmingCharacters(in: CharacterSet(charactersIn: "."))
        return normalized == Self.firefoxDohCanary || blocklist.isBlocked(name)
    }

    /// Forwards an allowed DNS query with concurrency cap, per-attempt timeout, and IPv4/IPv6 failover.
    /// Must be called on `queue`.
    private func forwardDns(_ query: Data, upstreams: [Network.NWEndpoint.Host], completion: @escaping (Data?) -> Void) {
        guard inFlight < Self.maxInFlightQueries else {
            completion(nil)
            return
        }
        inFlight += 1
        attemptForward(query, upstreams: upstreams, index: 0) { [weak self] reply in
            guard let self else { return }
            self.inFlight = max(0, self.inFlight - 1)
            completion(reply)
        }
    }

    private func attemptForward(
        _ query: Data,
        upstreams: [Network.NWEndpoint.Host],
        index: Int,
        completion: @escaping (Data?) -> Void
    ) {
        guard running, index < upstreams.count else {
            completion(nil)
            return
        }
        let connection = NWConnection(host: upstreams[index], port: Self.upstreamPort, using: .udp)
        var done = false

        let finish: (Data?) -> Void = { [weak self] data in
            guard !done else { return }
            done = true
            connection.stateUpdateHandler = nil
            connection.cancel()
            if let data, !data.isEmpty {
                completion(data)
            } else if let self, self.running, index + 1 < upstreams.count {
                self.attemptForward(query, upstreams: upstreams, index: index + 1, completion: completion)
            } else {
                completion(nil)
            }
        }

        queue.asyncAfter(deadline: .now() + Self.queryTimeoutSeconds) {
            finish(nil)
        }

        connection.stateUpdateHandler = { state in
            switch state {
            case .ready:
                connection.send(content: query, completion: .contentProcessed { error in
                    guard error == nil else {
                        finish(nil)
                        return
                    }
                    connection.receiveMessage { data, _, _, _ in
                        finish(data)
                    }
                })
            case .failed, .cancelled:
                finish(nil)
            default:
                break
            }
        }
        connection.start(queue: queue)
    }

    private func buildIPv4UdpReply(request: Data, ihl: Int, payload: Data) -> Data? {
        let udpLen = 8 + payload.count
        let totalLen = 20 + udpLen
        guard totalLen <= 65_535 else { return nil }
        var out = Data(count: totalLen)
        out[0] = 0x45
        out[2] = UInt8(totalLen >> 8)
        out[3] = UInt8(totalLen & 0xFF)
        out[8] = 64
        out[9] = 17
        out.replaceSubrange(12..<16, with: request[16..<20])
        out.replaceSubrange(16..<20, with: request[12..<16])
        let csum = onesComplementChecksum(out[0..<20])
        out[10] = UInt8(csum >> 8)
        out[11] = UInt8(csum & 0xFF)
        out[20] = request[ihl + 2]
        out[21] = request[ihl + 3]
        out[22] = request[ihl]
        out[23] = request[ihl + 1]
        out[24] = UInt8(udpLen >> 8)
        out[25] = UInt8(udpLen & 0xFF)
        out.replaceSubrange(28..<totalLen, with: payload)
        return out
    }

    private func buildIPv6UdpReply(request: Data, payload: Data) -> Data? {
        let udpLen = 8 + payload.count
        guard udpLen <= 65_535 else { return nil }
        var out = Data(count: 40 + udpLen)
        out[0] = 0x60 // IPv6
        out[4] = UInt8(udpLen >> 8)
        out[5] = UInt8(udpLen & 0xFF)
        out[6] = 17 // UDP
        out[7] = 64 // Hop limit
        // Swap src (8..<24) and dst (24..<40) IPv6 addresses.
        out.replaceSubrange(8..<24, with: request[24..<40])
        out.replaceSubrange(24..<40, with: request[8..<24])
        // UDP header
        out[40] = request[42]
        out[41] = request[43]
        out[42] = request[40]
        out[43] = request[41]
        out[44] = UInt8(udpLen >> 8)
        out[45] = UInt8(udpLen & 0xFF)
        out.replaceSubrange(48..<(40 + udpLen), with: payload)

        // IPv6 UDP checksum is mandatory (RFC 2460): pseudo-header + UDP segment.
        var pseudo = Data(capacity: 40 + udpLen)
        pseudo.append(out[8..<24])
        pseudo.append(out[24..<40])
        var lenBE = UInt32(udpLen).bigEndian
        withUnsafeBytes(of: &lenBE) { pseudo.append(contentsOf: $0) }
        pseudo.append(contentsOf: [0, 0, 0, 17])
        pseudo.append(out[40..<(40 + udpLen)])
        let csum = onesComplementChecksum(pseudo)
        let finalSum: UInt16 = csum == 0 ? 0xFFFF : csum
        out[46] = UInt8(finalSum >> 8)
        out[47] = UInt8(finalSum & 0xFF)
        return out
    }

    private func onesComplementChecksum(_ data: Data) -> UInt16 {
        var sum: UInt32 = 0
        var i = data.startIndex
        while i + 1 < data.endIndex {
            sum += (UInt32(data[i]) << 8) | UInt32(data[i + 1])
            i += 2
        }
        if i < data.endIndex { sum += UInt32(data[i]) << 8 }
        while (sum >> 16) != 0 { sum = (sum & 0xFFFF) + (sum >> 16) }
        return ~UInt16(sum & 0xFFFF)
    }

    /// Loads whichever verified list set is newer: App Group downloaded updates or bundled lists.
    /// Opens pre-compiled `.ktidx` files via memory mapping so dirty RAM stays well below 50 MB.
    private func loadBlocklists() -> Blocklist {
        let fm = FileManager.default
        let group = appGroup
        let rawBundled = Bundle.main.resourceURL
        let nestedBundled = rawBundled?.appendingPathComponent("BundledLists", isDirectory: true)
        let bundledRoot = (nestedBundled.map { fm.fileExists(atPath: $0.path) } == true) ? nestedBundled : rawBundled
        let bundledVersion: Int64 = bundledRoot
            .flatMap { try? String(contentsOf: $0.appendingPathComponent("lists.version"), encoding: .utf8) }
            .flatMap { Int64($0.trimmingCharacters(in: .whitespacesAndNewlines)) } ?? 0

        let downloadedDir = fm.containerURL(forSecurityApplicationGroupIdentifier: group)?
            .appendingPathComponent("lists", isDirectory: true)
        let useDownloaded = downloadedDir.flatMap { ListUpdates.installed(in: $0) }
            .map { $0.version > bundledVersion } ?? false

        let defaults = UserDefaults(suiteName: group) ?? .standard
        let categories: [BlockCategory]
        let customDomains: [String]
        if let raw = defaults.data(forKey: "lock_state"),
           let state = try? JSONDecoder().decode(LockState.self, from: raw) {
            categories = state.categories
            customDomains = state.customDomains
        } else {
            categories = []
            customDomains = []
        }

        let base = (useDownloaded ? downloadedDir : bundledRoot)
            .map { Blocklist.loadDirectory($0, categories: categories) } ?? Blocklist()
        if customDomains.isEmpty {
            return base
        }
        return base.merging(Blocklist.parsePlain(customDomains))
    }
}
