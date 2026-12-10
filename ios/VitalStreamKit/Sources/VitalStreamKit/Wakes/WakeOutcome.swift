/// How a background wake ended, for the wake log. Counts and the app's own labels only, never health values.
public enum WakeOutcome: Codable, Equatable, Sendable {
    /// The pass completed; this many records went to the server.
    case uploaded(Int)
    /// Health cannot be read while the iPhone is locked; the sync runs again after the next unlock.
    case locked
    /// No connection to the server.
    case noNetwork
    /// Mobile data is off for uploads and the iPhone is not on Wi-Fi.
    case waitingForWiFi
    /// iOS ended the time before the pass was done.
    case cutShort
    /// Syncing is not turned on for this pairing.
    case syncOff
    /// The sync stopped for another reason: its status label.
    case stopped(String)

    /// The outcome of a sync that ended `completed` with `report`, or stopped with `stop`.
    static func of(completed: Bool, report: SyncReport, stop: SyncStop?) -> WakeOutcome {
        if completed {
            return .uploaded(report.uploaded)
        }
        switch stop {
        case .healthLocked: return .locked
        case .offline: return .noNetwork
        case .mobileDataOff: return .waitingForWiFi
        case .interrupted, nil: return .cutShort
        case let stop?: return .stopped(stop.label)
        }
    }

    /// A follow-up pass after this one: uploads add up, anything else is what the last pass says.
    func then(_ next: WakeOutcome) -> WakeOutcome {
        if case .uploaded(let before) = self, case .uploaded(let after) = next {
            return .uploaded(before + after)
        }
        return next
    }

    public var text: String {
        switch self {
        case .uploaded(let count): count == 0 ? "Nothing new" : "Uploaded \(count)"
        case .locked: "iPhone locked"
        case .noNetwork: "No network"
        case .waitingForWiFi: "Waiting for Wi-Fi"
        case .cutShort: "Cut short"
        case .syncOff: "Sync off"
        case .stopped(let label): label
        }
    }
}

extension WakeOutcome {
    /// What a background task reports to the system.
    public var completed: Bool {
        if case .uploaded = self {
            return true
        }
        return self == .syncOff
    }
}
