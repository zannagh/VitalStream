import Foundation

/// Why a sync stopped. Never carries server text or health values.
public enum SyncStop: Error, Equatable, Sendable {
    case notPaired
    case unpaired
    /// 409: stale key epochs, no keys set up yet, or a second proposed device secret.
    case conflict
    case manifestRefused(ManifestRefusal)
    /// This iPhone's slot is not at a confirmed manifest: a key change waits for the server's head, or an account was reset
    /// and its first manifest is not stored yet.
    case manifestNotCurrent
    case queueSigningKeyChanged
    /// The server cannot vouch for the account's keys (503 without `Retry-After`): it needs its operator, not a retry.
    case unvouched
    /// A 4xx to the request for the account's key list (`GET sync/v1/phone-manifest`).
    case keyListRefused(Int)
    /// The server answered with its signed statement that it holds no key list for this account, while this iPhone
    /// holds the account's keys (a server reset or restore). It needs the server's operator, not a retry.
    case serverHasNoKeyList
    /// This iPhone holds no keys for the account (no slot of its own): there is nothing to seal under or check with.
    case noPhoneKeys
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
    /// Something unexpected: try again later.
    case tryLater
    /// 429 or 503: the server asked to come back shortly, and still did after several short waits.
    case serverBusy
    /// 5xx: the server failed.
    case serverError(Int)
    case offline
    /// HealthKit cannot be read while the iPhone is locked.
    case healthLocked
    /// Health gave fewer points of a heartbeat series or a route than it says the series holds; it is read again later.
    case healthIncomplete
    case storageUnavailable
    /// HealthKit did not answer a read in time; it was stopped and is asked again later.
    case healthTimedOut
    /// The server did not answer a request in time.
    case serverTimedOut
    /// iOS (a background task out of time) or the owner ended the sync before it was done.
    case interrupted
    /// The watchdog ended a sync that got nowhere in this step.
    case stalled(CrashPhase?)

    /// Stops that concern the account's keys: nothing is sealed or uploaded until they are resolved.
    public var concernsKeys: Bool {
        switch self {
        case .manifestRefused, .queueSigningKeyChanged, .unvouched, .keyListRefused, .serverHasNoKeyList,
             .noPhoneKeys: true
        default: false
        }
    }

    /// Stops that end by themselves: the sync goes on later without the owner doing anything.
    public var isWaiting: Bool {
        switch self {
        case .offline, .tryLater, .serverBusy, .serverError, .healthLocked, .healthIncomplete, .limitReached,
             .waitingForWiFiOrPower, .mobileDataOff, .contextOff, .healthTimedOut, .serverTimedOut, .interrupted,
             .stalled: true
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
            "A key change on this iPhone waits for the server. Open the app to finish it."
        case .queueSigningKeyChanged: "The server's queue-signing key is not the one this iPhone pinned at pairing."
        case .unvouched:
            "The server cannot vouch for this account's keys: what it stores is not what it last confirmed (a restore or a change to its database). Nothing is sent until its operator has looked at it."
        case .keyListRefused(let status):
            "The server refused to give this iPhone the account's key list (HTTP \(status)). Nothing is uploaded. Update the app, or check the server."
        case .serverHasNoKeyList:
            "The server says it holds no key list for this account, although this iPhone holds the account's keys (after a reset or restore of the server). Nothing is uploaded until its operator has looked at it."
        case .noPhoneKeys: "This iPhone holds no keys for this account. Unpair it, then recover with the recovery kit on this or another iPhone, or set the account up again."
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
        case .tryLater: "Something went wrong. VitalStream tries again by itself."
        case .serverBusy: "The server is busy. VitalStream tries again by itself shortly."
        case .serverError(let status): "The server has an error (HTTP \(status)). VitalStream tries again by itself."
        case .offline: "No connection to the server."
        case .healthLocked: "Health data can only be read while the iPhone is unlocked."
        case .healthIncomplete:
            "Health gave fewer points of a heartbeat series or a route than it holds. VitalStream reads it again later."
        case .storageUnavailable: "VitalStream could not read or save its sync state."
        case .healthTimedOut: "Health did not answer in time. VitalStream asks again at the next sync."
        case .serverTimedOut: "The server did not answer in time. VitalStream tries again at the next sync."
        case .interrupted: "The last sync ended before it was done. The next one goes on from there."
        case .stalled(let phase):
            "The last sync got stuck and was ended (\(phase?.rawValue ?? "Starting")). The next one starts over."
        }
    }

    /// The short word or words on the status chip.
    public var label: String {
        switch self {
        case .waitingForWiFiOrPower: "Waiting for Wi-Fi or power"
        case .mobileDataOff: "Waiting for Wi-Fi"
        case .limitReached: "Paused"
        case .healthLocked: "Waiting for unlock"
        case .serverBusy: "Server busy"
        case .serverError: "Server error"
        case .offline: "No connection"
        case .healthTimedOut: "Health did not answer"
        case .serverTimedOut: "Server did not answer"
        case .interrupted: "Interrupted"
        case .stalled: "Sync got stuck"
        case .unvouched, .serverHasNoKeyList: "Needs attention"
        case .noPhoneKeys: "No keys on this iPhone"
        default: isWaiting ? "Waiting" : "Sync stopped"
        }
    }

    /// How long until the sync goes on by itself while the app is open, after `failures` runs in a row that did not
    /// complete; nil when the regular triggers are enough.
    func resumeDelay(failures: Int, now: Date) -> Duration? {
        switch self {
        case .limitReached(let until):
            .seconds(max(1, until.timeIntervalSince(now).rounded(.up) + 1))
        case .serverBusy, .serverError, .serverTimedOut, .tryLater, .offline:
            .seconds(min(300, 30 << min(max(failures - 1, 0), 4)))
        default:
            nil
        }
    }

    /// Whether this is a failure to show as the last error, not just a wait for a condition.
    public var isFailure: Bool {
        switch self {
        case .notPaired, .waitingForWiFiOrPower, .mobileDataOff, .contextOff, .limitReached, .healthLocked,
             .interrupted: false
        default: true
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
