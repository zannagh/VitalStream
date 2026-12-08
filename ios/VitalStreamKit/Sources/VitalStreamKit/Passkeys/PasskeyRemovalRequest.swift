import Foundation

/// `POST /sync/v1/passkeys/{id}/removal`: when the phone signed, and its signature.
struct PasskeyRemovalRequest: Encodable, Sendable {
    let atMs: Int64
    let signature: Data
}
