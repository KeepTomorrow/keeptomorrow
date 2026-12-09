import CryptoKit
import Foundation

/// Signed blocklist updates matching scripts/publish-lists.sh, Android ListUpdates.kt and Windows Lists.cs.
public struct ListManifest: Equatable, Sendable {
    public struct Entry: Equatable, Hashable, Sendable {
        public let sha256: String
        public let size: Int64
        public let path: String

        public init(sha256: String, size: Int64, path: String) {
            self.sha256 = sha256
            self.size = size
            self.path = path
        }
    }

    public let version: Int64
    public let entries: [Entry]

    public init(version: Int64, entries: [Entry]) {
        self.version = version
        self.entries = entries
    }
}

public enum ListUpdates {
    public static let header = "keeptomorrow-lists 1"
    public static let maxFileSize: Int64 = 64 * 1024 * 1024

    /// Public Ed25519 key matching Android and Windows release builds.
    public static let productionPublicKeyHex = "2656e96cd0c784db0fca372f0974897db17fda21cc07de0b15626b339690bcf2"

    public static func verify(message: Data, signature: Data, publicKeyHex: String = productionPublicKeyHex) -> Bool {
        guard signature.count == 64, let keyData = data(fromHex: publicKeyHex),
              let key = try? Curve25519.Signing.PublicKey(rawRepresentation: keyData) else {
            return false
        }
        return key.isValidSignature(signature, for: message)
    }

    /// Parses a manifest: header, `version <n>`, then `<sha256> <size> <path>` per file.
    public static func parse(_ data: Data) -> ListManifest? {
        guard let text = String(data: data, encoding: .utf8) else { return nil }
        let lines = text.split(whereSeparator: \.isNewline)
            .map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }
            .filter { !$0.isEmpty }
        guard lines.count >= 3,
              lines[0] == header,
              lines[1].hasPrefix("version "),
              let version = Int64(lines[1].dropFirst(8)),
              version > 0 else {
            return nil
        }

        var entries: [ListManifest.Entry] = []
        var seenPaths = Set<String>()
        for line in lines.dropFirst(2) {
            let parts = line.split(separator: " ", omittingEmptySubsequences: false).map(String.init)
            guard parts.count == 3,
                  isSha256Hex(parts[0]),
                  let size = Int64(parts[1]),
                  size >= 1 && size <= maxFileSize,
                  isValidPath(parts[2]),
                  seenPaths.insert(parts[2]).inserted else {
                return nil
            }
            entries.append(ListManifest.Entry(sha256: parts[0], size: size, path: parts[2]))
        }
        return ListManifest(version: version, entries: entries)
    }

    /// Returns the verified manifest installed in `directory`, or nil if missing, tampered or incomplete.
    /// Streams files in 64 KB chunks so verification stays low-memory inside iOS Network Extensions.
    public static func installed(in directory: URL, publicKeyHex: String = productionPublicKeyHex) -> ListManifest? {
        let fm = FileManager.default
        let manifestURL = directory.appendingPathComponent("manifest")
        let sigURL = directory.appendingPathComponent("manifest.sig")
        guard let manifestData = try? Data(contentsOf: manifestURL),
              let sigData = try? Data(contentsOf: sigURL),
              verify(message: manifestData, signature: sigData, publicKeyHex: publicKeyHex),
              let manifest = parse(manifestData) else {
            return nil
        }
        for entry in manifest.entries {
            let fileURL = directory.appendingPathComponent(entry.path)
            guard let attrs = try? fm.attributesOfItem(atPath: fileURL.path),
                  let size = attrs[.size] as? NSNumber,
                  size.int64Value == entry.size,
                  let digest = sha256Hex(fileAt: fileURL),
                  digest == entry.sha256 else {
                return nil
            }
        }
        return manifest
    }

    /// Fetches and verifies a newer signed list set into `storageDirectory/lists`. Returns true if updated.
    public static func update(
        baseURL: URL = URL(string: "https://keeptomorrow.app")!,
        storageDirectory: URL,
        bundledVersion: Int64 = 0,
        publicKeyHex: String = productionPublicKeyHex,
        session: URLSession = .shared
    ) async throws -> Bool {
        let manifestData = try await fetch(url: baseURL.appendingPathComponent("lists/v1/manifest"), maxBytes: 65_536, session: session)
        let sigData = try await fetch(url: baseURL.appendingPathComponent("lists/v1/manifest.sig"), maxBytes: 64, session: session)
        guard verify(message: manifestData, signature: sigData, publicKeyHex: publicKeyHex),
              let manifest = parse(manifestData) else {
            throw NSError(domain: "ListUpdates", code: 1, userInfo: [NSLocalizedDescriptionKey: "Invalid list signature or manifest"])
        }

        let liveDir = storageDirectory.appendingPathComponent("lists", isDirectory: true)
        let current = installed(in: liveDir, publicKeyHex: publicKeyHex)
        guard manifest.version > max(current?.version ?? 0, bundledVersion) else { return false }

        let fm = FileManager.default
        let stagingDir = storageDirectory.appendingPathComponent("lists.new", isDirectory: true)
        try? fm.removeItem(at: stagingDir)
        try fm.createDirectory(at: stagingDir, withIntermediateDirectories: true)

        let existing = Set(current?.entries ?? [])
        for entry in manifest.entries {
            let target = stagingDir.appendingPathComponent(entry.path)
            try fm.createDirectory(at: target.deletingLastPathComponent(), withIntermediateDirectories: true)
            let oldFile = liveDir.appendingPathComponent(entry.path)
            if existing.contains(entry),
               let copied = try? Data(contentsOf: oldFile),
               Int64(copied.count) == entry.size,
               sha256Hex(copied) == entry.sha256 {
                try copied.write(to: target, options: .atomic)
                continue
            }
            let fileURL = baseURL.appendingPathComponent("lists/v1/\(entry.sha256)")
            let blob = try await fetch(url: fileURL, maxBytes: entry.size, session: session)
            guard Int64(blob.count) == entry.size, sha256Hex(blob) == entry.sha256 else {
                throw NSError(domain: "ListUpdates", code: 2, userInfo: [NSLocalizedDescriptionKey: "List file hash mismatch"])
            }
            try blob.write(to: target, options: .atomic)
        }

        try sigData.write(to: stagingDir.appendingPathComponent("manifest.sig"), options: .atomic)
        try manifestData.write(to: stagingDir.appendingPathComponent("manifest"), options: .atomic)
        // Pre-compile compact memory-mapped indexes in the main app so DnsFilter loads with minimal RAM.
        try Blocklist.compileDirectory(stagingDir)

        try? fm.removeItem(at: liveDir)
        try fm.moveItem(at: stagingDir, to: liveDir)
        return true
    }

    private static func fetch(url: URL, maxBytes: Int64, session: URLSession) async throws -> Data {
        var req = URLRequest(url: url)
        req.setValue("KeepTomorrow", forHTTPHeaderField: "User-Agent")
        let (data, response) = try await session.data(for: req)
        guard let http = response as? HTTPURLResponse, http.statusCode == 200 else {
            throw NSError(domain: "ListUpdates", code: 3, userInfo: [NSLocalizedDescriptionKey: "Download failed"])
        }
        guard Int64(data.count) <= maxBytes else {
            throw NSError(domain: "ListUpdates", code: 4, userInfo: [NSLocalizedDescriptionKey: "Downloaded file too large"])
        }
        return data
    }

    public static func sha256Hex(_ data: Data) -> String {
        SHA256.hash(data: data).map { String(format: "%02x", $0) }.joined()
    }

    public static func sha256Hex(fileAt url: URL) -> String? {
        guard let handle = try? FileHandle(forReadingFrom: url) else { return nil }
        defer { try? handle.close() }
        var hasher = SHA256()
        while let chunk = try? handle.read(upToCount: 65_536), !chunk.isEmpty {
            hasher.update(data: chunk)
        }
        return hasher.finalize().map { String(format: "%02x", $0) }.joined()
    }

    public static func data(fromHex hex: String) -> Data? {
        guard hex.count % 2 == 0 else { return nil }
        var out = Data(capacity: hex.count / 2)
        var idx = hex.startIndex
        while idx < hex.endIndex {
            let next = hex.index(idx, offsetBy: 2)
            guard let byte = UInt8(hex[idx..<next], radix: 16) else { return nil }
            out.append(byte)
            idx = next
        }
        return out
    }

    private static func isSha256Hex(_ s: String) -> Bool {
        s.count == 64 && s.allSatisfy { $0.isASCII && ($0.isNumber || ("a"..."f").contains($0)) }
    }

    private static func isValidPath(_ s: String) -> Bool {
        let parts = s.split(separator: "/", omittingEmptySubsequences: false)
        guard parts.count == 2, parts[0] == "blocklist" || parts[0] == "categories" else { return false }
        let name = String(parts[1])
        guard name.hasSuffix(".txt") || name.hasSuffix(".hashes") else { return false }
        let stem = name.hasSuffix(".txt") ? name.dropLast(4) : name.dropLast(7)
        return !stem.isEmpty && stem.allSatisfy { $0.isASCII && ($0.isLowercase || $0.isNumber || $0 == "-") }
    }
}
