import Foundation

/// `POST /sync/v1/handoff`: the handoff, the new phone and its upload key from the QR code, the sealed upload key, and this
/// phone's signature over all of it.
struct PhoneHandoffUpload: Encodable, Sendable {
    let handoffId: UUID
    let toDeviceId: UUID
    let toUploadKey: Data
    let enc: Data
    let ciphertext: Data
    let atMs: Int64
    let signature: Data
}
