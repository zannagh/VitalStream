import Foundation

/// A verified manifest, what to do with it, and the pin to store once the outcome is acted on.
public struct ManifestCheck: Sendable {
    public let manifest: KeyManifest
    public let pin: ManifestPin
    public let outcome: ManifestOutcome
}
