import Foundation

/// The server's answer to a phone-signed manifest it stored: the newest counter.
struct PhoneManifestReceiptAnswer: Decodable {
    let counter: Int64
}
