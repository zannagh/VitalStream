import Foundation

/// The server's answer to a phone-signed manifest it stored: the newest counter.
struct PhoneManifestReceiptAnswer: Decodable {
    let counter: Int64
    /// The manifest's hash; given by the server's receipt and by `phone-move/head`.
    let hash: Data?
}
