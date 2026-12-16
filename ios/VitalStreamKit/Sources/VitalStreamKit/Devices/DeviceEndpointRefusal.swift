import Foundation

/// An endpoint's own refusal: a 409 whose body names the rule that refused (`{"reason": …}`), as the phone manifest intake
/// answers. The device middleware's 409 (another secret proposed) has no body, and neither has a proxy's refusal, so only
/// this one says the endpoint judged the request. Thrown only to callers that ask for it (`sendReadingRefusal`).
public struct DeviceEndpointRefusal: Error, Equatable, Sendable {
    public let reason: String

    /// The refusal `data` names, if `http` is a 409 with a reason.
    static func read(_ data: Data, _ http: HTTPURLResponse) -> DeviceEndpointRefusal? {
        guard http.statusCode == 409, let body = try? JSONDecoder().decode(Body.self, from: data) else {
            return nil
        }
        return DeviceEndpointRefusal(reason: body.reason)
    }

    private struct Body: Decodable {
        let reason: String
    }
}
