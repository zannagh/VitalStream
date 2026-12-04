import Foundation

/// Durable storage for the one manifest that was signed last. `save` must not return before the bytes are on disk.
protocol PhoneManifestOutbox {
    func load() throws -> Data?
    func save(_ signed: Data) throws
}
