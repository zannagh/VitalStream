import Foundation

/// The phone's request for the server's keys: the move, its code from the QR, and the phone's one-time X25519 key.
struct PhoneMoveHandoffRequest: Encodable {
    let moveId: UUID
    let code: Data
    let publicKey: Data
}
