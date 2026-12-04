import Foundation

/// The signing state of one account: what the server confirmed last, the bytes it confirmed lately, and what was signed
/// since.
///
/// A real store must keep every field as one piece, `futureRun` included: without it a phone with no server time would
/// start counting future-dated manifests from zero again.
struct PhoneManifestSlot: Equatable {
    /// How many confirmed manifests are kept to send again: as many as a correction may need.
    static let keptSent = PhoneManifestCorrections.maxRun + 1

    var base: PhoneManifestBase
    /// Signed since `base`, oldest first, each built on the one before: up to 16 manifests, perhaps with corrections.
    var unconfirmed: [Data] = []
    /// The last confirmed manifests, oldest first, in case the server loses them.
    var sent: [Data] = []
    /// How many manifests in a row might be future-dated.
    var futureRun = FutureRunCount()
}
