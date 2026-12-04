import Foundation

/// Why the phone will not sign a manifest.
enum PhoneManifestSigningError: Error, Equatable {
    /// The signed manifest in the outbox is not the one before this one: signing would split the chain.
    case conflictsWithOutbox
}
