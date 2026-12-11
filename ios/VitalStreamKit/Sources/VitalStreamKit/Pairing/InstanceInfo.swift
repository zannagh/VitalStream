import Foundation

/// A server's answer to `GET /auth/instance`, which needs no sign-in: how to get an account there, and the oldest app
/// version it works with. An answer that does not read as this is not from a VitalStream server.
public struct InstanceInfo: Decodable, Equatable, Sendable {
    public enum SignUp: String, Decodable, Sendable {
        /// Anyone can create an account.
        case open
        /// An account needs an invite code from the server's owner.
        case invite
    }

    public let signUp: SignUp
    /// The oldest app version that works with this server, as `0.1.0`.
    public let minApp: String
    private let version: Int

    private enum CodingKeys: String, CodingKey {
        case version = "v"
        case signUp
        case minApp
    }

    /// The server's answer, or nil when no VitalStream server gave one: unreachable, another status, or another body.
    public static func fetch(from server: ServerAddress, session: URLSession = APISession.make()) async -> InstanceInfo? {
        guard let data = try? await APIClient(baseURL: server.url, session: session).send("auth/instance", method: "GET"),
              let info = try? JSONDecoder().decode(InstanceInfo.self, from: data), info.version == 1
        else {
            return nil
        }
        return info
    }

    /// Whether `appVersion` is older than `minApp`. Versions compare number by number; a missing or unreadable number
    /// counts as 0.
    public func needsUpdate(appVersion: String) -> Bool {
        let (app, minimum) = (Self.numbers(appVersion), Self.numbers(minApp))
        let count = max(app.count, minimum.count)
        let padded = { (numbers: [Int]) in numbers + Array(repeating: 0, count: count - numbers.count) }
        return padded(app).lexicographicallyPrecedes(padded(minimum))
    }

    private static func numbers(_ version: String) -> [Int] {
        version.split(separator: ".").map { Int($0) ?? 0 }
    }
}
