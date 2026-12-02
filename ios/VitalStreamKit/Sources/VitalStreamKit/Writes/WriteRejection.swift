/// Why the phone does not apply an item. The raw value is the reason the server's ack takes.
public enum WriteRejection: String, Error, Equatable, Sendable {
    /// The owner said no.
    case declined
    /// The signature, the signed fields or the payload did not hold together.
    case badSignature = "bad-signature"
    /// The type, tier, confirmation, value, unit or times are outside what this phone allows.
    case notAllowed = "not-allowed"
    /// A delete whose target is not a sample this credential wrote through this app.
    case targetMismatch = "target-mismatch"
    /// HealthKit refused or failed.
    case failed
    /// Not a refusal: the phone cannot decide right now (no device key yet, Health locked). Never recorded or sent;
    /// the item is looked at again by the next sync.
    case unavailable
}
