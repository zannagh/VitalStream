import Foundation
@testable import VitalStreamKit

/// A refusal as the server sends it, thrown the way the real `DeviceSession` surfaces it (its proposing path: a 401 is
/// `unpaired`, a 409 `conflict`, anything else the client's `APIError`), so the code under test meets what it meets live.
enum FakeRefusal: Sendable, Equatable {
    /// The phone manifest intake's own refusal: 409 with `{"reason": …}`.
    case intake(String)
    /// An answer without the endpoint's reason: the device middleware's 409 or 400, a proxy's 403, a 5xx.
    case status(Int)

    /// What the session throws; an endpoint's reason only to a caller that reads it (`sendReadingRefusal`).
    func surfaced(readingRefusal: Bool) -> any Error {
        switch self {
        case .intake(let reason) where readingRefusal:
            return DeviceEndpointRefusal(reason: reason)
        case .intake:
            return DeviceSessionError.conflict
        case .status(let code):
            return Self.surfaced(code)
        }
    }

    static func surfaced(_ status: Int) -> any Error {
        let http = HTTPURLResponse(url: URL(string: "https://server.invalid")!, statusCode: status, httpVersion: nil, headerFields: nil)!
        switch APIStatus.error(for: http) {
        case .unauthorized?: return DeviceSessionError.unpaired
        case .status(409)?: return DeviceSessionError.conflict
        case let error?: return error
        case nil: return APIError.notHTTP
        }
    }
}
