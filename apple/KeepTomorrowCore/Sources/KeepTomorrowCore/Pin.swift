import CryptoKit
import Foundation

/// Trusted-person PIN validation, salted PBKDF2-HMAC-SHA256 hashing, and exponential backoff.
public enum Pin {
    public static let minLength = 4
    public static let defaultIterations = 210_000
    private static let maxWaitSeconds: TimeInterval = 24 * 60 * 60

    public struct Hash: Codable, Equatable, Sendable {
        public let salt: Data
        public let hash: Data
        public let iterations: Int

        public init(salt: Data, hash: Data, iterations: Int) {
            self.salt = salt
            self.hash = hash
            self.iterations = iterations
        }
    }

    public static func isValid(_ pin: String) -> Bool {
        pin.count >= minLength && pin.allSatisfy(\.isASCII) && pin.allSatisfy(\.isNumber)
    }

    public static func create(_ pin: String, iterations: Int = defaultIterations) -> Hash {
        var saltBytes = [UInt8](repeating: 0, count: 16)
        for i in saltBytes.indices { saltBytes[i] = UInt8.random(in: 0...255) }
        let salt = Data(saltBytes)
        let derived = pbkdf2SHA256(password: Data(pin.utf8), salt: salt, iterations: iterations, keyLength: 32)
        return Hash(salt: salt, hash: derived, iterations: iterations)
    }

    public static func matches(_ pin: String, _ stored: Hash) -> Bool {
        guard stored.iterations > 0 else { return false }
        let derived = pbkdf2SHA256(password: Data(pin.utf8), salt: stored.salt, iterations: stored.iterations, keyLength: stored.hash.count)
        return constantTimeEqual(derived, stored.hash)
    }

    /// Wait after `failures` wrong tries: 0s for first 2, then 30s, 60s, 120s... capped at 24h.
    public static func waitAfter(failures: Int) -> TimeInterval {
        guard failures >= 3 else { return 0 }
        let shift = min(failures - 3, 20)
        return min(30.0 * Double(1 << shift), maxWaitSeconds)
    }

    private static func constantTimeEqual(_ a: Data, _ b: Data) -> Bool {
        guard a.count == b.count else { return false }
        var diff: UInt8 = 0
        for (x, y) in zip(a, b) { diff |= x ^ y }
        return diff == 0
    }

    /// Pure CryptoKit PBKDF2-HMAC-SHA256 so it builds identically on iOS, macOS and Linux CI.
    private static func pbkdf2SHA256(password: Data, salt: Data, iterations: Int, keyLength: Int) -> Data {
        let key = SymmetricKey(data: password)
        let hashLength = 32
        let blocks = (keyLength + hashLength - 1) / hashLength
        var output = Data()
        output.reserveCapacity(blocks * hashLength)

        for blockIndex in 1...blocks {
            var blockSalt = salt
            var be = UInt32(blockIndex).bigEndian
            withUnsafeBytes(of: &be) { blockSalt.append(contentsOf: $0) }
            var u = Data(HMAC<SHA256>.authenticationCode(for: blockSalt, using: key))
            var t = u
            if iterations > 1 {
                for _ in 2...iterations {
                    u = Data(HMAC<SHA256>.authenticationCode(for: u, using: key))
                    for i in 0..<t.count { t[i] ^= u[i] }
                }
            }
            output.append(t)
        }
        return output.prefix(keyLength)
    }
}
