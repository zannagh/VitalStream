import Foundation

/// One stored record the server gives for the test read (`GET /sync/v1/phone-move/samples`): sealed as stored, with its
/// data key sealed to its group key at `groupEpoch`.
public struct PhoneMoveTestRecord: Decodable, Sendable {
    public let uuid: UUID
    public let type: String
    public let group: String
    public let groupEpoch: Int64
    public let startUs: Int64
    public let endUs: Int64
    public let sourceId: UUID
    public let payloadVersion: Int32
    public let nonce: Data
    public let ciphertext: Data
    public let enc: Data
    public let wrapped: Data
    public let commitTag: Data
}
