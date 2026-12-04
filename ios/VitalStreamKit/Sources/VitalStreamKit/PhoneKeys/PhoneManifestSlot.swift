import Foundation

/// The signing state of one account: what the server confirmed last and what was signed since. That is one
/// manifest, or future-dated ones followed by their correction.
struct PhoneManifestSlot: Equatable {
    var base: PhoneManifestBase
    var unconfirmed: [Data] = []
    /// How many manifests in a row might be future-dated.
    var futureRun = FutureRunCount()
}
