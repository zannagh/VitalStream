import Foundation

/// A change of keys was sent and no clear answer came: the server may have taken it. Then both recovery kits must be kept.
public enum PhoneSendFailure: Error, Equatable, Sendable {
    case mayHaveArrived

    /// `error` itself when it proves that the server did not take the request, else `mayHaveArrived`.
    static func after(_ error: any Error) -> any Error {
        provesNotTaken(error) ? error : mayHaveArrived
    }

    /// Only a refusal by the server, or a connection that was never made. A timeout, a lost connection, a 5xx, an answer that
    /// does not read, or a failure to store something after the answer prove nothing.
    static func provesNotTaken(_ error: any Error) -> Bool {
        switch error {
        case is PhoneRecoveryRefusal, is DeviceEndpointRefusal, is CancellationError: true
        case DeviceSessionError.unpaired, DeviceSessionError.conflict, DeviceSessionError.withdrawn: true
        case APIError.unauthorized: true
        case APIError.status(let status): (400..<500).contains(status) && status != 408
        case let error as URLError: neverConnected.contains(error.code)
        default: false
        }
    }

    private static let neverConnected: Set<URLError.Code> = [
        .notConnectedToInternet, .dataNotAllowed, .internationalRoamingOff, .cannotFindHost, .dnsLookupFailed,
        .cannotConnectToHost, .appTransportSecurityRequiresSecureConnection, .serverCertificateUntrusted,
        .serverCertificateHasBadDate, .serverCertificateHasUnknownRoot, .serverCertificateNotYetValid,
    ]
}
