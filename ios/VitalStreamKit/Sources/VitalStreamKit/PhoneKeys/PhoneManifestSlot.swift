import Foundation

/// The signing state of one account: what the server confirmed last and what was signed since. That is one
/// manifest, or future-dated ones followed by their correction.
struct PhoneManifestSlot: Equatable {
    var base: PhoneManifestBase
    var unconfirmed: [Data] = []
    /// Manifests signed in a row without a server time, so without a second clock to tell whether they are future-dated.
    var signedWithoutServer = 0
}
