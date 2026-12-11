import Foundation
import Observation

/// The server picked on the first screen: the default one, preselected, or the person's own. It is a hint for creating
/// an account and for the warning when a scanned code names another server; a code's own server is the one the phone
/// pairs with. Kept across launches.
@MainActor
@Observable
public final class ServerChoice {
    /// The default server. A build names another with `VS_DEFAULT_SERVER` in `VitalStream.xcconfig`.
    public static let defaultText = "https://vitalstream.zannagh.me"
    public static let noServer = "No VitalStream server answers at this address."
    static let key = "chosenServer"

    public let defaultServer: ServerAddress
    public private(set) var server: ServerAddress

    @ObservationIgnored private let defaults: UserDefaults
    @ObservationIgnored private let session: URLSession

    /// `configured`: the build's default server, if it names a usable one; otherwise `defaultText`.
    public init(configured: String? = nil, defaults: UserDefaults = .standard, session: URLSession = APISession.make()) {
        let fallback = configured.flatMap { ServerAddress($0) } ?? ServerAddress(Self.defaultText)!
        defaultServer = fallback
        server = defaults.string(forKey: Self.key).flatMap { ServerAddress($0) } ?? fallback
        self.defaults = defaults
        self.session = session
    }

    public var isDefault: Bool {
        server == defaultServer
    }

    /// Chooses a typed address (`host`, `host:port` or `https://host:port`) once a VitalStream server answers there.
    /// Returns what to show when it is not chosen, nil when it is.
    public func use(_ text: String) async -> String? {
        guard let address = ServerAddress(text) else {
            return PairingTexts.addressFormat
        }
        guard await InstanceInfo.fetch(from: address, session: session) != nil else {
            return Self.noServer
        }
        server = address
        defaults.set(address.url.absoluteString, forKey: Self.key)
        return nil
    }

    public func useDefault() {
        server = defaultServer
        defaults.removeObject(forKey: Self.key)
    }

    /// Asks the chosen server how to get an account there.
    public func signUpAdvice(appVersion: String) async -> SignUpAdvice {
        let server = server
        return SignUpAdvice(await InstanceInfo.fetch(from: server, session: session), server: server, appVersion: appVersion)
    }
}
