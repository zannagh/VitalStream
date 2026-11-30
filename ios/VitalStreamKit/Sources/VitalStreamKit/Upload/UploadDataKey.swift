import Foundation

/// A batch's sealed data key, as the server's `DataKeyUpload`.
public struct UploadDataKey: Equatable, Sendable, Codable {
    public let hpkeEnc: Data
    public let wrappedDek: Data
    public let commitTag: Data
}
