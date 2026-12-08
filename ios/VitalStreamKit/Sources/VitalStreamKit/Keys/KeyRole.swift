import Foundation

/// The role of a pinned Ed25519 key. It is part of the fingerprint, so a key's fingerprint for one role never matches
/// another role.
public enum KeyRole: String, Sendable {
    /// The identity key IK, which signs key manifests.
    case identity = "ik"
    /// The queue-signing key QSK, which signs write-queue items.
    case queueSigning = "qsk"
    /// An identity key that only a phone holds, so its fingerprint never matches a server-made one.
    case phoneIdentity = "phone-ik"
    /// A new phone's upload key, as both phones show it for the owner to compare at a move between phones.
    case phoneUpload = "phone-upload"
    /// A browser reader's X25519 key, shown as eight words on the web page and on the phone before approving it.
    case browserReader = "browser-reader"
    /// An API reader's or webhook's X25519 receiver key, shown as eight words on the phone before it re-approves the key.
    case apiReceiver = "api-receiver"
}
