import Foundation

/// One sealed sample of a batch, as the server's `SampleUpload`.
public struct UploadSample: Equatable, Sendable, Codable {
    public let uuid: UUID
    public let type: String
    public let startUs: Int64
    public let endUs: Int64
    public let sourceId: UUID
    public let payloadVersion: Int32
    public let nonce: Data
    /// Ciphertext followed by the tag.
    public let ciphertext: Data
}
