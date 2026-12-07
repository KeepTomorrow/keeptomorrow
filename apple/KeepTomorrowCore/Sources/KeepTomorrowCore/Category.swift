import Foundation

/// Optional extra blocklists. Gambling itself is always on and is not a category.
public enum BlockCategory: String, Codable, CaseIterable, Hashable, Comparable, Sendable {
    case crypto
    case trading
    case skins

    public static func < (lhs: BlockCategory, rhs: BlockCategory) -> Bool {
        lhs.rawValue < rhs.rawValue
    }

    public var title: String {
        switch self {
        case .crypto: return "Crypto trading"
        case .trading: return "Stock, CFD and forex trading"
        case .skins: return "Skin trading markets"
        }
    }

    public var phrase: String {
        switch self {
        case .crypto: return "crypto trading"
        case .trading: return "stock and forex trading"
        case .skins: return "skin markets"
        }
    }

    public var description: String {
        switch self {
        case .crypto: return "Exchanges, trading apps and memecoin sites."
        case .trading: return "Brokers, CFD and forex platforms, prop-trading challenges."
        case .skins: return "Marketplaces for game skins. Steam itself stays allowed."
        }
    }

    public var fileName: String { "\(rawValue).hashes" }
}
