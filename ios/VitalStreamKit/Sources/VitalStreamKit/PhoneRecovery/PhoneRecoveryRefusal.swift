import Foundation

/// Why a recovery could not go on, on the recovering phone.
public enum PhoneRecoveryRefusal: Error, Equatable, Sendable {
    /// The kit's key epoch and counter were not given: without them an older manifest could be served.
    case kitNumbersMissing
    /// The old phone has not handed its key over yet (or the handoff ended).
    case notHandedOver
    /// The code does not open the account's recovery seal.
    case wrongCode
    /// The server's manifest and seal do not belong together, or not to this account.
    case notTheAccountsSeal
    /// A key the root key opened is not the one its seal or the manifest names.
    case keysDoNotFit
    /// The owner did not type back the asked groups of the new code.
    case newCodeNotConfirmed
    /// The server refused the request (409); the server says why, the app shows a general text.
    case refused
    /// This phone is not (or no longer) the account's recovery device.
    case notRecoveryDevice
}
