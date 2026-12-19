import Foundation

/// Compact domain blocklist supporting memory-mapped `.ktidx` indexes, plain-text lists
/// (HaGeZi, regulator lists) and 8-byte big-endian FNV-1a `.hashes` files (scripts/hash_lists.py).
/// Blocking a domain also blocks all of its subdomains.
///
/// Each domain is stored as its 64-bit FNV-1a hash (same as Android Blocklist.kt and Windows Blocklist.cs).
/// For ~770,000 domains a `.ktidx` file is ~6.1 MB and maps read-only with almost zero
/// dirty RAM, staying well below the 50 MB iOS Network Extension limit.
public struct Blocklist: Sendable {
    public static let indexMagic = Data("KTIDX02\0".utf8)
    public static let coreIndexFileName = "core.ktidx"
    private static let hostsAddresses: Set<String> = ["0.0.0.0", "127.0.0.1", "::", "::1"]

    private enum HashTable: Sendable {
        case memory([UInt64])
        case mapped(Data, Int)

        var count: Int {
            switch self {
            case .memory(let values): return values.count
            case .mapped(_, let count): return count
            }
        }

        func contains(_ target: UInt64) -> Bool {
            switch self {
            case .memory(let values):
                var low = 0
                var high = values.count - 1
                while low <= high {
                    let mid = low + (high - low) / 2
                    let value = values[mid]
                    if value == target { return true }
                    if value < target { low = mid + 1 } else { high = mid - 1 }
                }
                return false

            case .mapped(let data, let count):
                guard count > 0 else { return false }
                return data.withUnsafeBytes { raw in
                    var low = 0
                    var high = count - 1
                    while low <= high {
                        let mid = low + (high - low) / 2
                        let offset = 8 + mid * 8
                        let value = Blocklist.readBigEndianUInt64(raw, at: offset)
                        if value == target { return true }
                        if value < target { low = mid + 1 } else { high = mid - 1 }
                    }
                    return false
                }
            }
        }
    }

    private let tables: [HashTable]

    public init() {
        self.tables = []
    }

    private init(tables: [HashTable]) {
        self.tables = tables.filter { $0.count > 0 }
    }

    public var count: Int {
        tables.reduce(0) { $0 + $1.count }
    }

    public static func categoryIndexFileName(for category: BlockCategory) -> String {
        "\(category.rawValue).ktidx"
    }

    /// 64-bit FNV-1a hash of a normalized lowercase domain (matches hash_lists.py, Android and Windows).
    public static func hash64(forNormalizedDomain domain: String) -> UInt64 {
        var h: UInt64 = 0xcbf29ce484222325
        for byte in domain.utf8 {
            h ^= UInt64(byte)
            h &*= 0x100000001b3
        }
        return h
    }

    /// Parses one or more plain-text domain lists (plain domains, hosts lines, or `||domain^` rules).
    public static func parsePlain(_ texts: [String]) -> Blocklist {
        var hashes: [UInt64] = []
        for text in texts {
            text.enumerateLines { line, _ in
                if let normalized = parseLine(line) {
                    hashes.append(hash64(forNormalizedDomain: normalized))
                }
            }
        }
        return Blocklist(tables: [.memory(sortUnique(hashes))])
    }

    /// Parses binary `.hashes` files of concatenated 8-byte big-endian FNV-1a hashes.
    public static func parseHashes(_ blobs: [Data]) -> Blocklist {
        var hashes: [UInt64] = []
        for blob in blobs where blob.count >= 8 {
            appendHashes(from: blob, into: &hashes)
        }
        return Blocklist(tables: [.memory(sortUnique(hashes))])
    }

    /// Opens a pre-compiled `.ktidx` file using read-only memory mapping (near-zero dirty RAM).
    public static func openIndex(at url: URL) -> Blocklist? {
        guard let data = try? Data(contentsOf: url, options: .mappedIfSafe),
              data.count >= 8,
              (data.count - 8) % 8 == 0,
              data.prefix(8) == indexMagic else {
            return nil
        }
        let count = (data.count - 8) / 8
        return Blocklist(tables: count > 0 ? [.mapped(data, count)] : [])
    }

    /// Writes a sorted, deduplicated `.ktidx` file atomically.
    @discardableResult
    public static func writeIndex(hashes: [UInt64], to url: URL) throws -> Int {
        let unique = sortUnique(hashes)
        var out = Data(capacity: 8 + unique.count * 8)
        out.append(indexMagic)
        for value in unique {
            var be = value.bigEndian
            withUnsafeBytes(of: &be) { out.append(contentsOf: $0) }
        }
        try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        try out.write(to: url, options: .atomic)
        return unique.count
    }

    /// Streams `.txt` and `.hashes` files into a single sorted `.ktidx` file without holding Strings in RAM.
    @discardableResult
    public static func compileIndex(from files: [URL], to outputURL: URL) throws -> Int {
        var hashes: [UInt64] = []
        for file in files {
            try collectHashes(from: file, into: &hashes)
        }
        return try writeIndex(hashes: hashes, to: outputURL)
    }

    /// Pre-compiles `blocklist/core.ktidx` and `categories/<cat>.ktidx` in a list root directory.
    public static func compileDirectory(_ root: URL) throws {
        let fm = FileManager.default
        let blocklistDir = root.appendingPathComponent("blocklist", isDirectory: true)
        if let files = try? fm.contentsOfDirectory(at: blocklistDir, includingPropertiesForKeys: nil) {
            let sources = files.filter { $0.pathExtension == "txt" || $0.pathExtension == "hashes" }
            if !sources.isEmpty {
                try compileIndex(from: sources, to: blocklistDir.appendingPathComponent(coreIndexFileName))
            }
        }
        let catDir = root.appendingPathComponent("categories", isDirectory: true)
        for category in BlockCategory.allCases {
            let source = catDir.appendingPathComponent(category.fileName)
            if fm.fileExists(atPath: source.path) {
                let target = catDir.appendingPathComponent(categoryIndexFileName(for: category))
                try compileIndex(from: [source], to: target)
            }
        }
    }

    /// Loads the core blocklist and enabled categories from a list root, preferring memory-mapped `.ktidx` files.
    public static func loadDirectory(_ root: URL, categories: [BlockCategory]) -> Blocklist {
        let fm = FileManager.default
        var tables: [HashTable] = []

        let blocklistDir = root.appendingPathComponent("blocklist", isDirectory: true)
        let coreIndex = blocklistDir.appendingPathComponent(coreIndexFileName)
        if let mapped = openIndex(at: coreIndex) {
            tables.append(contentsOf: mapped.tables)
        } else if let files = try? fm.contentsOfDirectory(at: blocklistDir, includingPropertiesForKeys: nil) {
            let sources = files.filter { $0.pathExtension == "txt" || $0.pathExtension == "hashes" }
            var hashes: [UInt64] = []
            for file in sources {
                try? collectHashes(from: file, into: &hashes)
            }
            if !hashes.isEmpty {
                tables.append(.memory(sortUnique(hashes)))
            }
        }

        let catDir = root.appendingPathComponent("categories", isDirectory: true)
        for category in categories {
            let idxURL = catDir.appendingPathComponent(categoryIndexFileName(for: category))
            if let mapped = openIndex(at: idxURL) {
                tables.append(contentsOf: mapped.tables)
            } else {
                let rawURL = catDir.appendingPathComponent(category.fileName)
                if let blob = try? Data(contentsOf: rawURL, options: .mappedIfSafe) {
                    var hashes: [UInt64] = []
                    appendHashes(from: blob, into: &hashes)
                    if !hashes.isEmpty {
                        tables.append(.memory(sortUnique(hashes)))
                    }
                }
            }
        }

        return Blocklist(tables: tables)
    }

    /// Returns which optional categories exist in a list root (as `.ktidx` or `.hashes`).
    public static func availableCategories(in root: URL) -> [BlockCategory] {
        let fm = FileManager.default
        let catDir = root.appendingPathComponent("categories", isDirectory: true)
        return BlockCategory.allCases.filter { category in
            fm.fileExists(atPath: catDir.appendingPathComponent(categoryIndexFileName(for: category)).path)
                || fm.fileExists(atPath: catDir.appendingPathComponent(category.fileName).path)
        }
    }

    public func merging(_ other: Blocklist) -> Blocklist {
        Blocklist(tables: tables + other.tables)
    }

    /// True if `name` or any parent domain of `name` is blocked.
    public func isBlocked(_ name: String) -> Bool {
        guard !tables.isEmpty, let normalized = Self.normalizeDomain(name) else { return false }

        var slice = Substring(normalized)
        while !slice.isEmpty {
            let candidate = String(slice)
            let h = Self.hash64(forNormalizedDomain: candidate)
            for table in tables where table.contains(h) {
                return true
            }
            guard let dot = slice.firstIndex(of: ".") else { break }
            slice = slice[slice.index(after: dot)...]
        }
        return false
    }

    /// One entry: a plain domain, a hosts-file line or a `||domain^` rule.
    internal static func parseLine(_ raw: String) -> String? {
        let withoutComment = raw.split(separator: "#", maxSplits: 1, omittingEmptySubsequences: false).first.map(String.init) ?? ""
        let trimmed = withoutComment.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty, !trimmed.hasPrefix("!") else { return nil }
        let parts = trimmed.split(whereSeparator: \.isWhitespace)
        guard let first = parts.first else { return nil }
        var entry = (parts.count > 1 && hostsAddresses.contains(String(first))) ? String(parts[1]) : String(first)
        if entry.hasPrefix("||") { entry.removeFirst(2) }
        if entry.hasSuffix("^") { entry.removeLast() }
        if entry.hasPrefix("*.") { entry.removeFirst(2) }
        return normalizeDomain(entry)
    }

    /// Lowercase, no trailing dot, at least two labels, ASCII domain characters only.
    internal static func normalizeDomain(_ raw: String) -> String? {
        var name = raw.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        while name.hasSuffix(".") { name.removeLast() }
        guard name.count >= 3, name.count <= 253,
              name.contains("."), !name.hasPrefix("."), !name.contains("..") else {
            return nil
        }
        for byte in name.utf8 {
            let valid = (byte >= 97 && byte <= 122) || (byte >= 48 && byte <= 57) || byte == 45 || byte == 95 || byte == 46
            if !valid { return nil }
        }
        return name
    }

    private static func collectHashes(from file: URL, into hashes: inout [UInt64]) throws {
        switch file.pathExtension.lowercased() {
        case "hashes":
            let blob = try Data(contentsOf: file, options: .mappedIfSafe)
            appendHashes(from: blob, into: &hashes)
        case "txt":
            try streamPlainFile(file) { normalized in
                hashes.append(hash64(forNormalizedDomain: normalized))
            }
        default:
            break
        }
    }

    private static func appendHashes(from blob: Data, into hashes: inout [UInt64]) {
        let entries = blob.count / 8
        guard entries > 0 else { return }
        hashes.reserveCapacity(hashes.count + entries)
        blob.withUnsafeBytes { raw in
            for i in 0..<entries {
                hashes.append(readBigEndianUInt64(raw, at: i * 8))
            }
        }
    }

    /// Reads a plain-text list in 64 KB chunks so large files never spike RAM.
    private static func streamPlainFile(_ url: URL, yield: (String) -> Void) throws {
        let handle = try FileHandle(forReadingFrom: url)
        defer { try? handle.close() }
        var carry = Data()
        let newline = UInt8(ascii: "\n")

        while let chunk = try handle.read(upToCount: 65_536), !chunk.isEmpty {
            var start = chunk.startIndex
            while let nl = chunk[start...].firstIndex(of: newline) {
                let lineData: Data
                if carry.isEmpty {
                    lineData = chunk[start..<nl]
                } else {
                    carry.append(chunk[start..<nl])
                    lineData = carry
                    carry.removeAll(keepingCapacity: true)
                }
                if let s = String(data: lineData, encoding: .utf8),
                   let normalized = parseLine(s) {
                    yield(normalized)
                }
                start = chunk.index(after: nl)
            }
            if start < chunk.endIndex {
                carry.append(chunk[start..<chunk.endIndex])
            }
        }
        if !carry.isEmpty,
           let s = String(data: carry, encoding: .utf8),
           let normalized = parseLine(s) {
            yield(normalized)
        }
    }

    private static func sortUnique(_ values: [UInt64]) -> [UInt64] {
        guard values.count > 1 else { return values }
        var sorted = values
        sorted.sort()
        var out: [UInt64] = []
        out.reserveCapacity(sorted.count)
        var last: UInt64?
        for v in sorted where v != last {
            out.append(v)
            last = v
        }
        return out
    }

    private static func readBigEndianUInt64(_ raw: UnsafeRawBufferPointer, at offset: Int) -> UInt64 {
        (UInt64(raw[offset]) << 56)
            | (UInt64(raw[offset + 1]) << 48)
            | (UInt64(raw[offset + 2]) << 40)
            | (UInt64(raw[offset + 3]) << 32)
            | (UInt64(raw[offset + 4]) << 24)
            | (UInt64(raw[offset + 5]) << 16)
            | (UInt64(raw[offset + 6]) << 8)
            | UInt64(raw[offset + 7])
    }
}
