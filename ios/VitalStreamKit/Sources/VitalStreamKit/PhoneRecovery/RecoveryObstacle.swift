import Foundation

/// Why the server did not say where the recovery stands. None of these ends the recovery: the owner tries again or leaves.
public enum RecoveryObstacle: Equatable, Sendable {
    /// This iPhone has no connection.
    case offline
    /// The server did not answer; whether it is gone for good, nobody here can know.
    case noAnswer
    /// The server answered with something else, such as a 404 or a 503.
    case serverError
    /// The server answered that it does not know this iPhone (401, 403). `accessMayHaveEnded`: longer ago than a recovery
    /// device may ask, so that alone can be the reason.
    case unknownDevice(accessMayHaveEnded: Bool)
    /// Something failed on this iPhone, such as a full disk. It says nothing about the server.
    case thisPhone

    /// How long the server lets a recovery device ask.
    static let recoveryDeviceLifetime: TimeInterval = 7 * 86_400

    init(_ error: any Error, record: PairingRecord, now: Date) {
        switch error {
        case DeviceSessionError.unpaired, PhoneRecoveryRefusal.notRecoveryDevice:
            self = .unknownDevice(
                accessMayHaveEnded: now.timeIntervalSince(record.pairedAt) >= Self.recoveryDeviceLifetime)
        case let error as URLError:
            let offline: Set<URLError.Code> = [.notConnectedToInternet, .dataNotAllowed, .internationalRoamingOff]
            self = offline.contains(error.code) ? .offline : .noAnswer
        case is APIError, is PhoneRecoveryRefusal, is DeviceEndpointRefusal, is PhoneManifestRefusal, is VS1Error, is DecodingError,
             DeviceSessionError.conflict:
            self = .serverError
        default:
            self = .thisPhone
        }
    }

    var isAnswer: Bool {
        self != .offline && self != .noAnswer && self != .thisPhone
    }
}
