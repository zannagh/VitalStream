import Foundation

/// Why a sync stopped. Never carries server text or health values.
public enum SyncStop: Error, Equatable, Sendable {
    case notPaired
    case unpaired
    /// 409: stale key epochs, no keys set up yet, or a second proposed device secret.
    case conflict
    case manifestRefused(ManifestRefusal)
    /// The server's statement that the manifest is current is missing, wrong or too old.
    case manifestNotCurrent
    case queueSigningKeyChanged
    case confirmationRequired(KeyChange)
    /// 403: unpaired, or waiting for the owner's confirmation after a reset.
    case notAllowed
    case storageFull
    /// The re-scan's history waits for an inexpensive network (not cellular or Low Data Mode) or charging.
    case waitingForWiFiOrPower
    /// "Upload over mobile data" is Off and the iPhone is not on Wi-Fi: nothing uploads until it is.
    case mobileDataOff
    /// 423: the account has location and device data turned off, so the server refuses it. Only that data waits.
    case contextOff
    /// 429 with a long `Retry-After`, or 413: no upload before `until`. Nothing is lost: the anchors stay.
    case limitReached(until: Date)
    case batchRefused(Int)
    /// 429, 503 or a failing server: try again later.
    case tryLater
    case offline
    /// HealthKit cannot be read while the iPhone is locked.
    case healthLocked
    /// Health gave fewer points of a heartbeat series or a route than it says the series holds; it is read again later.
    case healthIncomplete
    case storageUnavailable

    /// Stops that concern the server's keys: nothing is sealed or uploaded until they are resolved.
    public var concernsKeys: Bool {
        switch self {
        case .manifestRefused, .queueSigningKeyChanged, .confirmationRequired: true
        default: false
        }
    }

    /// Stops that end by themselves: the sync goes on later without the owner doing anything.
    public var isWaiting: Bool {
        switch self {
        case .offline, .tryLater, .healthLocked, .healthIncomplete, .limitReached, .waitingForWiFiOrPower,
             .mobileDataOff, .contextOff: true
        default: false
        }
    }

    public var explanation: String {
        switch self {
        case .notPaired: "This iPhone is not paired."
        case .unpaired: "The server no longer accepts this iPhone. Pair it again."
        case .conflict: "The server refused the request. Check on its web page that the keys are set up and read its notices."
        case .manifestRefused(let refusal): Self.explain(refusal)
        case .manifestNotCurrent:
            "The server could not show that its keys are current. Check the date and time on this iPhone and the server."
        case .queueSigningKeyChanged: "The server's queue-signing key is not the one this iPhone pinned at pairing."
        case .confirmationRequired: "The server's keys were replaced because one may have leaked. Confirm that it was you."
        case .notAllowed: "The server does not accept uploads from this iPhone. Check its web page."
        case .storageFull: "The server's storage limit for this account is reached."
        case .waitingForWiFiOrPower:
            "Recent data is up to date. Your history waits for Wi-Fi or for the iPhone to charge, or for \"Upload over mobile data\" to be set to Everything."
        case .contextOff:
            "The account has location and device data turned off on its web page, so none of it is sent. Turn it on there, or off here."
        case .mobileDataOff:
            "Uploads over mobile data are off in Settings. VitalStream continues on Wi-Fi."
        case .limitReached(let until):
            "The server's upload limit is reached. VitalStream continues after \(until.formatted(date: .abbreviated, time: .shortened))."
        case .batchRefused(let status): "The server refused an upload (HTTP \(status))."
        case .tryLater: "The server is busy or unavailable. VitalStream tries again later."
        case .offline: "No connection to the server."
        case .healthLocked: "Health data can only be read while the iPhone is unlocked."
        case .healthIncomplete:
            "Health gave fewer points of a heartbeat series or a route than it holds. VitalStream reads it again later."
        case .storageUnavailable: "VitalStream could not read or save its sync state."
        }
    }

    private static func explain(_ refusal: ManifestRefusal) -> String {
        let reason = switch refusal {
        case .malformed: "the key list is not well formed"
        case .wrongUser: "the key list belongs to another account"
        case .counterAhead: "the key list is dated in the future"
        case .badSignature: "the key list's signature is wrong"
        case .badCrossSignature: "the previous key did not sign the new one correctly"
        case .fingerprintMismatch: "the keys are not the ones shown at pairing"
        case .rollback: "the server sent an older key list than before"
        case .brokenChain: "the identity key changed without a signature of the pinned key (for example after a reset)"
        }
        return "Sync is stopped: \(reason). Nothing is uploaded. If you expected this, unpair and pair again."
    }
}
