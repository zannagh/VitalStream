import Foundation

/// The counter and signing time of an accepted manifest.
public struct ManifestTime: Equatable, Sendable {
    public let counter: Int64
    public let signedAtMs: Int64
}
