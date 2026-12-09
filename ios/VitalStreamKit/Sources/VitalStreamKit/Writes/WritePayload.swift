import Foundation

/// The plaintext of a queued write, after it was opened with the device key and unpadded.
struct WritePayload: Decodable, Equatable {
    let v: Int
    let writeId: UUID
    let op: String
    let type: String
    let consumer: String
    let credentialId: UUID
    let startUs: Int64?
    let endUs: Int64?
    let value: Double?
    let unit: String?
    /// Menstrual flow only, 0 or 1 (equally long, so the sealed size says nothing). Optional, so items sealed without
    /// it still open.
    let cycleStart: Int?
    let sampleUuid: UUID?
    /// The client's idempotency key, which its own signature covers on an account whose phone holds the keys.
    let idempotencyKey: String?

    static func decode(_ plain: Data) throws -> WritePayload {
        let payload = try JSONDecoder().decode(WritePayload.self, from: plain)
        guard payload.v == 1 else {
            throw WriteRejection.badSignature
        }
        return payload
    }
}
