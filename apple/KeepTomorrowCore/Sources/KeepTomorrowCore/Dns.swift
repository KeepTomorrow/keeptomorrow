import Foundation

/// Minimal RFC 1035 DNS query parser and NXDOMAIN reply builder for local VPN filtering.
public enum Dns {
    /// Extracts the queried domain name from a raw DNS query packet, or nil if malformed / not a query.
    public static func queryName(from packet: Data) -> String? {
        guard packet.count >= 12 else { return nil }
        let flags = (UInt16(packet[2]) << 8) | UInt16(packet[3])
        if (flags & 0x8000) != 0 { return nil } // Not a query.
        let qdcount = (UInt16(packet[4]) << 8) | UInt16(packet[5])
        guard qdcount >= 1 else { return nil }

        var index = 12
        var labels: [String] = []
        while index < packet.count {
            let length = Int(packet[index])
            if length == 0 {
                return labels.isEmpty ? nil : labels.joined(separator: ".").lowercased()
            }
            if (length & 0xC0) != 0 { return nil } // Compression pointer not valid in query name.
            index += 1
            guard index + length <= packet.count else { return nil }
            let slice = packet[index..<(index + length)]
            guard let label = String(bytes: slice, encoding: .ascii), !label.isEmpty else { return nil }
            labels.append(label)
            index += length
        }
        return nil
    }

    /// Builds an NXDOMAIN (RCODE 3) response echoing the query's transaction ID and question section.
    public static func nxdomain(for query: Data) -> Data? {
        guard let end = questionEnd(in: query) else { return nil }
        var reply = Data(count: end)
        reply[0] = query[0]
        reply[1] = query[1]
        // QR=1, preserve OPCODE and RD; RA=1, RCODE=3 (NXDOMAIN).
        reply[2] = (query[2] & 0x79) | 0x80
        reply[3] = 0x83
        reply[4] = 0
        reply[5] = 1 // QDCOUNT = 1
        // ANCOUNT, NSCOUNT, ARCOUNT = 0
        reply.replaceSubrange(12..<end, with: query[12..<end])
        return reply
    }

    private static func questionEnd(in packet: Data) -> Int? {
        guard packet.count >= 12 else { return nil }
        var index = 12
        while index < packet.count {
            let length = Int(packet[index])
            if length == 0 {
                let end = index + 1 + 4 // zero label + QTYPE (2) + QCLASS (2)
                return end <= packet.count ? end : nil
            }
            if (length & 0xC0) != 0 { return nil }
            index += 1 + length
        }
        return nil
    }
}
