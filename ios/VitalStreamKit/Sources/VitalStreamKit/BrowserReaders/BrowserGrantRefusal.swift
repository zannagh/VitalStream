import Foundation

/// Why a browser grant was refused, in the order the checks run; the raw values are the shared vector's reasons.
public enum BrowserGrantRefusal: String, Error, Sendable {
    case malformed
    case unknownVersion = "unknown_version"
    case otherAccount = "other_account"
    case badSignature = "bad_signature"
    case badLifetime = "bad_lifetime"
    case clockAhead = "clock_ahead"
    case expired
}
