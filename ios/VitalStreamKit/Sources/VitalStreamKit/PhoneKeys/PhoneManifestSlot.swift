import Foundation

/// The signing state of one account: what the server confirmed last and the one signed manifest it has not confirmed.
struct PhoneManifestSlot: Equatable {
    var base: PhoneManifestBase
    var unconfirmed: Data?
}
