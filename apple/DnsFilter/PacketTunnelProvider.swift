import Foundation
import KeepTomorrowCore
import Network
import NetworkExtension

/// Local DNS-only VPN extension for iOS, iPadOS and macOS.
/// Answers blocked domain queries with NXDOMAIN and forwards allowed queries to upstream DNS.
final class PacketTunnelProvider: NEPacketTunnelProvider {
    private static let tunnelV4 = "10.111.222.1"
    private static let dnsV4 = "10.111.222.2"
    private static let upstreamHost = NWEndpoint.Host("9.9.9.9")
    private static let upstreamPort = NWEndpoint.Port(integerLiteral: 53)

    private var blocklist = Blocklist()
    private let queue = DispatchQueue(label: "app.keeptomorrow.dnsfilter")
    private var running = false

    override func startTunnel(options: [String: NSObject]? = nil, completionHandler: @escaping (Error?) -> Void) {
        blocklist = loadBlocklists()

        let settings = NEPacketTunnelNetworkSettings(tunnelRemoteAddress: Self.dnsV4)
        let ipv4 = NEIPv4Settings(addresses: [Self.tunnelV4], subnetMasks: ["255.255.255.255"])
        ipv4.includedRoutes = [NEIPv4Route(destinationAddress: Self.dnsV4, subnetMask: "255.255.255.255")]
        settings.ipv4Settings = ipv4

        let dns = NEDNSSettings(servers: [Self.dnsV4])
        dns.matchDomains = [""] // Intercept all DNS queries on the device.
        settings.dnsSettings = dns
        settings.mtu = 1500

        setTunnelNetworkSettings(settings) { [weak self] error in
            if let error {
                completionHandler(error)
                return
            }
            self?.running = true
            self?.readPackets()
            completionHandler(nil)
        }
    }

    override func stopTunnel(with reason: NEProviderStopReason, completionHandler: @escaping () -> Void) {
        running = false
        completionHandler()
    }

    private func readPackets() {
        packetFlow.readPackets { [weak self] packets, protocols in
            guard let self, self.running else { return }
            for (packet, proto) in zip(packets, protocols) {
                if proto.intValue == AF_INET {
                    self.handleIPv4(packet)
                }
            }
            self.readPackets()
        }
    }

    /// Parses IPv4 UDP port 53 packets, returns NXDOMAIN for blocked domains, or forwards allowed queries.
    private func handleIPv4(_ packet: Data) {
        guard packet.count >= 28 else { return }
        let version = packet[0] >> 4
        let ihl = Int(packet[0] & 0x0F) * 4
        guard version == 4, ihl >= 20, packet.count >= ihl + 8, packet[9] == 17 else { return } // UDP only
        let dstPort = (UInt16(packet[ihl + 2]) << 8) | UInt16(packet[ihl + 3])
        guard dstPort == 53 else { return }
        let dnsQuery = Data(packet[(ihl + 8)...])
        guard let name = Dns.queryName(from: dnsQuery) else { return }

        if blocklist.isBlocked(name) {
            if let nx = Dns.nxdomain(for: dnsQuery), let response = buildIPv4UdpReply(request: packet, ihl: ihl, payload: nx) {
                packetFlow.writePackets([response], withProtocols: [NSNumber(value: AF_INET)])
            }
            return
        }

        forwardDns(dnsQuery) { [weak self] reply in
            guard let self, let reply,
                  let wrapped = self.buildIPv4UdpReply(request: packet, ihl: ihl, payload: reply) else { return }
            self.packetFlow.writePackets([wrapped], withProtocols: [NSNumber(value: AF_INET)])
        }
    }

    private func forwardDns(_ query: Data, completion: @escaping @Sendable (Data?) -> Void) {
        let connection = NWConnection(host: Self.upstreamHost, port: Self.upstreamPort, using: .udp)
        connection.stateUpdateHandler = { state in
            switch state {
            case .ready:
                connection.send(content: query, completion: .contentProcessed { error in
                    guard error == nil else {
                        connection.cancel()
                        completion(nil)
                        return
                    }
                    connection.receiveMessage { data, _, _, _ in
                        connection.cancel()
                        completion(data)
                    }
                })
            case .failed, .cancelled:
                completion(nil)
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
        out[0] = 0x45 // IPv4, IHL=5
        out[2] = UInt8(totalLen >> 8)
        out[3] = UInt8(totalLen & 0xFF)
        out[8] = 64 // TTL
        out[9] = 17 // UDP
        // Swap src and dst IPv4 addresses.
        out.replaceSubrange(12..<16, with: request[16..<20])
        out.replaceSubrange(16..<20, with: request[12..<16])
        let csum = ipv4Checksum(out[0..<20])
        out[10] = UInt8(csum >> 8)
        out[11] = UInt8(csum & 0xFF)
        // UDP header: swap ports, set length, checksum 0 (valid for IPv4 UDP).
        out[20] = request[ihl + 2]
        out[21] = request[ihl + 3]
        out[22] = request[ihl]
        out[23] = request[ihl + 1]
        out[24] = UInt8(udpLen >> 8)
        out[25] = UInt8(udpLen & 0xFF)
        out.replaceSubrange(28..<totalLen, with: payload)
        return out
    }

    private func ipv4Checksum(_ header: Data) -> UInt16 {
        var sum: UInt32 = 0
        var i = header.startIndex
        while i + 1 < header.endIndex {
            sum += (UInt32(header[i]) << 8) | UInt32(header[i + 1])
            i += 2
        }
        while (sum >> 16) != 0 { sum = (sum & 0xFFFF) + (sum >> 16) }
        return ~UInt16(sum & 0xFFFF)
    }

    private func loadBlocklists() -> Blocklist {
        var list = Blocklist()
        let bundle = Bundle.main
        if let dir = bundle.resourceURL?.appendingPathComponent("blocklist"),
           let files = try? FileManager.default.contentsOfDirectory(at: dir, includingPropertiesForKeys: nil) {
            let texts = files.filter { $0.pathExtension == "txt" }.compactMap { try? String(contentsOf: $0, encoding: .utf8) }
            let hashes = files.filter { $0.pathExtension == "hashes" }.compactMap { try? Data(contentsOf: $0) }
            list = list.merging(Blocklist.parsePlain(texts)).merging(Blocklist.parseHashes(hashes))
        }
        let defaults = UserDefaults(suiteName: "group.app.keeptomorrow") ?? .standard
        if let raw = defaults.data(forKey: "lock_state"),
           let state = try? JSONDecoder().decode(LockState.self, from: raw),
           let catDir = bundle.resourceURL?.appendingPathComponent("categories") {
            let catBlobs = state.categories.compactMap { try? Data(contentsOf: catDir.appendingPathComponent($0.fileName)) }
            list = list.merging(Blocklist.parseHashes(catBlobs))
        }
        return list
    }
}
