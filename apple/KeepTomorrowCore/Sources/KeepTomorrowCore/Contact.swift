import Foundation

/// Trusted-person contact details and domain extraction for site reports.
/// Matches server/src/trusted.ts and server/src/reports.ts.
public struct Contact: Codable, Equatable, Sendable {
    public let email: String
    public let name: String?

    public init(email: String, name: String?) {
        self.email = email
        self.name = name
    }

    public static func parseEmail(_ input: String) -> String? {
        let cleaned = input.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        guard cleaned.count <= 254 else { return nil }
        let parts = cleaned.split(separator: "@", omittingEmptySubsequences: false)
        guard parts.count == 2, !parts[0].isEmpty else { return nil }
        let local = parts[0]
        let host = parts[1]
        if local.contains(where: { $0.isWhitespace || "<>()[] ,;:\"".contains($0) }) { return nil }
        let labels = host.split(separator: ".", omittingEmptySubsequences: false)
        guard labels.count >= 2 else { return nil }
        let validHost = labels.allSatisfy { label in
            !label.isEmpty && label.allSatisfy { $0.isASCII && ($0.isLowercase || $0.isNumber || $0 == "-") }
        }
        return validHost ? cleaned : nil
    }

    public static func isValidName(_ input: String) -> Bool {
        let trimmed = input.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return true }
        guard trimmed.count <= 40 else { return false }
        return trimmed.unicodeScalars.allSatisfy { scalar in
            CharacterSet.letters.contains(scalar) || " '-’".unicodeScalars.contains(scalar)
        }
    }

    public static func make(email: String, name: String) -> Contact? {
        guard let parsed = parseEmail(email), isValidName(name) else { return nil }
        let trimmedName = name.trimmingCharacters(in: .whitespacesAndNewlines)
        return Contact(email: parsed, name: trimmedName.isEmpty ? nil : trimmedName)
    }
}

public enum Reports {
    /// Extracts a plain lowercase domain from user input (domain or pasted URL).
    public static func domain(from input: String) -> String? {
        let trimmed = input.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        guard !trimmed.isEmpty else { return nil }
        let raw = trimmed.contains("://") ? trimmed : "https://\(trimmed)"
        guard let url = URL(string: raw), let host = url.host?.trimmingCharacters(in: CharacterSet(charactersIn: ".")) else {
            return nil
        }
        let labels = host.split(separator: ".", omittingEmptySubsequences: false)
        guard labels.count >= 2, host.count <= 253 else { return nil }
        let ok = labels.allSatisfy { label in
            !label.isEmpty && label.count <= 63 && label.allSatisfy { $0.isASCII && ($0.isLowercase || $0.isNumber || $0 == "-") }
        }
        return ok ? host : nil
    }
}
