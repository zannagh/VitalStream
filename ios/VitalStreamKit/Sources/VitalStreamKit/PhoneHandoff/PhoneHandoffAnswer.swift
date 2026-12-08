import Foundation

/// `GET /sync/v1/handoff`: the handoff waiting for this device, with the old phone's upload key sealed to the QR code's key.
struct PhoneHandoffAnswer: Decodable, Sendable {
    let handoffId: UUID
    let enc: Data
    let ciphertext: Data
}
