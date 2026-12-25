import Foundation
import KeepTomorrowCore

extension RestrictionLevel {
    var localizedTitle: String {
        switch self {
        case .light: return String(localized: "Light")
        case .standard: return String(localized: "Standard")
        case .strict: return String(localized: "Strict")
        }
    }
}

extension BlockCategory {
    var localizedTitle: String {
        switch self {
        case .crypto: return String(localized: "Crypto trading")
        case .trading: return String(localized: "Stock, CFD and forex trading")
        case .skins: return String(localized: "Skin trading markets")
        }
    }

    var localizedDescription: String {
        switch self {
        case .crypto: return String(localized: "Exchanges, trading apps and memecoin sites.")
        case .trading: return String(localized: "Brokers, CFD and forex platforms, prop-trading challenges.")
        case .skins: return String(localized: "Marketplaces for game skins. Steam itself stays allowed.")
        }
    }
}
