import Foundation

/// The server's own refusal of a grant upload (a 409 with a reason, `docs/web-reading.md`).
public struct BrowserGrantUploadRefused: Error, Equatable, Sendable {
    public let reason: String

    public init(reason: String) {
        self.reason = reason
    }

    /// What the person reads.
    public var message: String {
        switch reason {
        case "too_many": "This account has the most approved browsers it can have. Stop an old browser in the list first."
        case "unknown_request":
            "This request has expired or was already used. Start a new approval in the browser. "
                + "If you only just started it, check this iPhone’s date and time."
        case "clock_ahead", "expired", "bad_lifetime":
            "The server refused the approval’s dates. Check this iPhone’s date and time, then start a new approval in the browser."
        case "answered": "This request was already answered. Start a new approval in the browser."
        case "stopped": "This browser was stopped. Start a new approval in the browser."
        case "key_epoch", "group_epoch", "not_listed", "no_manifest":
            "The server’s key list differs from the one this iPhone signed. Start a new approval and review the data again."
        case "bad_signature", "other_account":
            "The server does not accept this iPhone’s signature for this account. Start a new approval in the browser."
        case "other_request": "The approval does not match the browser’s request. Start a new approval in the browser."
        case "malformed", "unknown_version":
            "The server could not read the approval. Update this app and the server, then start a new approval."
        case "wraps", "id_taken": "The server could not accept this approval. Start a new approval in the browser."
        default: "The server refused this approval. Start a new approval in the browser."
        }
    }
}
