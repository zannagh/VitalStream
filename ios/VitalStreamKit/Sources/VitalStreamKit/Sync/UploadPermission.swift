import Foundation

/// The network this iPhone is on, as far as uploads care.
public struct NetworkSituation: Equatable, Sendable {
    public enum Path: Equatable, Sendable {
        /// The system has not said yet. Treated like a metered network, so nothing goes out by mistake.
        case unknown
        /// No network. Uploads are not held back: they fail as offline.
        case offline
        /// Wi-Fi or wired, neither expensive nor in Low Data Mode.
        case unmetered
        /// Mobile data or a hotspot.
        case expensive
        /// Low Data Mode.
        case lowData
    }

    public let path: Path
    public let isCharging: Bool

    public init(path: Path, isCharging: Bool) {
        self.path = path
        self.isCharging = isCharging
    }

    public var isMetered: Bool {
        switch path {
        case .unknown, .expensive, .lowData: true
        case .offline, .unmetered: false
        }
    }

    /// Plain words for the diagnostics screen.
    public var summary: String {
        let network = switch path {
        case .unknown: "Network not known yet"
        case .offline: "No network"
        case .unmetered: "Wi-Fi or wired"
        case .expensive: "Mobile data or hotspot"
        case .lowData: "Low Data Mode"
        }
        return "\(network), \(isCharging ? "charging" : "not charging")"
    }
}

/// What may upload right now, from the setting and the situation.
public struct UploadPermission: Equatable, Sendable {
    /// New data (the recent window), and small things such as context events.
    public let recent: Bool
    /// History: a re-scan, a new type's past, anything before the recent window.
    public let history: Bool

    public init(recent: Bool, history: Bool) {
        self.recent = recent
        self.history = history
    }

    public static let everything = UploadPermission(recent: true, history: true)

    /// On an unmetered network, or offline, everything may go. On a metered one the setting decides: Off holds
    /// everything back (charging does not change that: the data is still mobile data), Recent only lets the recent
    /// window go and history waits for Wi-Fi or charging, Everything lets it all go.
    public static func evaluate(setting: MobileDataSetting, situation: NetworkSituation) -> UploadPermission {
        guard situation.isMetered else {
            return .everything
        }
        switch setting {
        case .off: return UploadPermission(recent: false, history: false)
        case .recentOnly: return UploadPermission(recent: true, history: situation.isCharging)
        case .everything: return .everything
        }
    }

    /// Why uploads wait, or nil when nothing does.
    public func waitReason(situation: NetworkSituation) -> String? {
        if !recent {
            return "Uploads over mobile data are off (\(situation.summary)). They continue on Wi-Fi."
        }
        if !history {
            return "History waits for Wi-Fi or charging (\(situation.summary)); recent data is sent."
        }
        return nil
    }
}
