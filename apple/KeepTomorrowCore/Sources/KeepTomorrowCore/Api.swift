import Foundation

/// HTTP client for KeepTomorrow's server (device alerts and anonymous site reports).
public final class KeepTomorrowApi: AlertsTransport, Sendable {
    public enum Platform: String, Sendable {
        case ios
        case macos
    }

    public struct DeviceCredentials: Codable, Equatable, Sendable {
        public let id: String
        public let secret: String

        public init(id: String, secret: String) {
            self.id = id
            self.secret = secret
        }
    }

    private struct StatusEnvelope: Decodable {
        struct TrustedInfo: Decodable { let confirmed: Bool }
        let trusted: TrustedInfo?
    }

    public let baseURL: URL
    private let session: URLSession

    public init(baseURL: URL = URL(string: "https://keeptomorrow.app")!, session: URLSession = .shared) {
        self.baseURL = baseURL
        self.session = session
    }

    public func register(platform: Platform, mode: UnlockMode) async throws -> DeviceCredentials {
        let modeWire = mode == .trustedPerson ? "trusted" : "waiting"
        let (data, _) = try await send(path: "/api/devices", method: "POST", body: ["platform": platform.rawValue, "mode": modeWire])
        return try JSONDecoder().decode(DeviceCredentials.self, from: data)
    }

    public func setTrusted(device: DeviceCredentials, contact: Contact) async throws {
        var body: [String: String] = ["email": contact.email]
        if let name = contact.name { body["name"] = name }
        let rawLocale = Bundle.main.preferredLocalizations.first ?? Locale.current.language.languageCode?.identifier ?? "en"
        body["locale"] = String(rawLocale.split(whereSeparator: { $0 == "-" || $0 == "_" }).first ?? "en").lowercased()
        _ = try await send(path: "/api/devices/\(device.id)/trusted", method: "PUT", bearer: device.secret, body: body)
    }

    public func checkIn(device: DeviceCredentials) async throws {
        _ = try await send(path: "/api/devices/\(device.id)/check-in", method: "POST", bearer: device.secret)
    }

    public func confirmedStatus(device: DeviceCredentials) async throws -> Bool? {
        let (data, _) = try await sendRaw(path: "/api/devices/\(device.id)", method: "GET", bearer: device.secret)
        return try JSONDecoder().decode(StatusEnvelope.self, from: data).trusted?.confirmed
    }

    public func unlockRequested(device: DeviceCredentials, days: Int) async throws {
        let clamped = max(0, min(60, days))
        let payload = try JSONSerialization.data(withJSONObject: ["type": "unlock_requested", "days": clamped])
        _ = try await sendRaw(path: "/api/devices/\(device.id)/events", method: "POST", bearer: device.secret, body: payload)
    }

    public func unlockCancelled(device: DeviceCredentials) async throws {
        _ = try await send(path: "/api/devices/\(device.id)/events", method: "POST", bearer: device.secret, body: ["type": "unlock_cancelled"])
    }

    public func leave(device: DeviceCredentials) async throws {
        _ = try await send(path: "/api/devices/\(device.id)", method: "PATCH", bearer: device.secret, body: ["mode": "waiting"])
    }

    public func remove(device: DeviceCredentials) async throws {
        _ = try await send(path: "/api/devices/\(device.id)", method: "DELETE", bearer: device.secret)
    }

    public func reportSite(domain: String) async -> Bool {
        guard let clean = Reports.domain(from: domain) else { return false }
        do {
            _ = try await send(path: "/api/report", method: "POST", body: ["domain": clean])
            return true
        } catch {
            return false
        }
    }

    private func send(path: String, method: String, bearer: String? = nil, body: [String: String]? = nil) async throws -> (Data, HTTPURLResponse) {
        let encoded = try body.map { try JSONSerialization.data(withJSONObject: $0) }
        return try await sendRaw(path: path, method: method, bearer: bearer, body: encoded)
    }

    private func sendRaw(path: String, method: String, bearer: String? = nil, body: Data? = nil) async throws -> (Data, HTTPURLResponse) {
        var req = URLRequest(url: baseURL.appendingPathComponent(path.trimmingCharacters(in: CharacterSet(charactersIn: "/"))))
        req.httpMethod = method
        req.setValue("KeepTomorrow", forHTTPHeaderField: "User-Agent")
        if let bearer { req.setValue("Bearer \(bearer)", forHTTPHeaderField: "Authorization") }
        if let body {
            req.httpBody = body
            req.setValue("application/json", forHTTPHeaderField: "Content-Type")
        }
        let (data, response) = try await session.data(for: req)
        guard let http = response as? HTTPURLResponse, (200..<300).contains(http.statusCode) else {
            let code = (response as? HTTPURLResponse)?.statusCode ?? 0
            throw NSError(domain: "KeepTomorrowApi", code: code, userInfo: [NSLocalizedDescriptionKey: "Server answered \(code)"])
        }
        return (data, http)
    }
}
