import Foundation

/// A manifest that passed the rules, with the pin it leads to. The pin is not yet released to a caller.
struct VerifiedManifest {
    let manifest: PhoneManifest
    let pin: PhoneManifestPin
}
