import CryptoKit
import Foundation

/// Domain blocklist supporting plain-text lists (HaGeZi, regulator lists) and SHA-256 hashed private lists.
/// Blocking a domain also blocks all of its subdomains.
public struct Blocklist: Sendable {
    private let domains: Set<String>
    private let hashes: Set<Data>

    public init(domains: Set<String> = [], hashes: Set<Data> = []) {
        self.domains = domains
        self.hashes = hashes
    }

    public var count: Int { domains.count + hashes.count }

    /// Parses one or more plain-text domain lists (comments starting with '#' and blank lines ignored).
    public static func parsePlain(_ texts: [String]) -> Blocklist {
        var domains = Set<String>()
        for text in texts {
            text.enumerateLines { line, _ in
                let trimmed = line.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
                guard !trimmed.isEmpty, !trimmed.hasPrefix("#") else { return }
                let host = trimmed.trimmingCharacters(in: CharacterSet(charactersIn: "."))
                if !host.isEmpty { domains.insert(host) }
            }
        }
        return Blocklist(domains: domains)
    }

    /// Parses a binary `.hashes` file of concatenated 32-byte SHA-256 digests of lowercase domains.
    public static func parseHashes(_ blobs: [Data]) -> Blocklist {
        var hashes = Set<Data>()
        for blob in blobs where blob.count >= 32 {
            let entries = blob.count / 32
            for i in 0..<entries {
                let start = blob.startIndex + i * 32
                hashes.insert(blob[start..<(start + 32)])
            }
        }
        return Blocklist(hashes: hashes)
    }

    public func merging(_ other: Blocklist) -> Blocklist {
        Blocklist(domains: domains.union(other.domains), hashes: hashes.union(other.hashes))
    }

    /// True if `name` or any parent domain of `name` is blocked.
    public func isBlocked(_ name: String) -> Bool {
        let normalized = name.trimmingCharacters(in: .whitespacesAndNewlines)
            .trimmingCharacters(in: CharacterSet(charactersIn: "."))
            .lowercased()
        guard !normalized.isEmpty else { return false }

        var slice = Substring(normalized)
        while !slice.isEmpty {
            let candidate = String(slice)
            if domains.contains(candidate) { return true }
            if !hashes.isEmpty {
                let digest = Data(SHA256.hash(data: Data(candidate.utf8)))
                if hashes.contains(digest) { return true }
            }
            guard let dot = slice.firstIndex(of: ".") else { break }
            slice = slice[slice.index(after: dot)...]
        }
        return false
    }
}
