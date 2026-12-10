import Foundation
@testable import VitalStreamKit

/// The sign-in, unlock, pairing and enrollment routes, with every status overridable by path.
final class FakeAccountServer: Sendable {
    let answers = Locked<[String: Int]>([:])
    let offeredServer = Locked<String?>(nil)
    let relyingParty = Locked<String?>(nil)
    let deviceId = UUID()
    /// Holds the answer for one path until the test signals `release`, after signalling `entered`.
    let hold = Locked<(path: String, entered: DispatchSemaphore, release: DispatchSemaphore)?>(nil)

    func answer(_ request: URLRequest) -> (Int, [String: String], Data) {
        let path = request.url?.path() ?? ""
        let host = request.url?.host() ?? ""
        if let held = hold.withLock({ $0 }), held.path == path {
            held.entered.signal()
            held.release.wait()
        }
        let override = answers.withLock { $0[path] }
        if let override {
            return (override, [:], Data())
        }
        switch path {
        case "/auth/apple/app/nonce":
            return json(#"{"nonce":"server-nonce","handle":"h"}"#)
        case "/auth/apple/app", "/auth/login":
            return (204, ["Set-Cookie": "__Host-vs_session=abc; path=/; secure; httponly"], Data())
        case "/auth/login/start":
            let party = relyingParty.withLock { $0 } ?? host
            return json(
                #"{"ceremony":"handle","options":{"challenge":"AQID","rpId":"\#(party)"}}"#,
                ["Set-Cookie": "__Host-vs_ceremony=xyz; path=/; secure; httponly"]
            )
        case "/account/devices/pairing":
            let server = offeredServer.withLock { $0 } ?? "https://\(host)"
            return json(PairingFixtures.offerJSON(server: server))
        case "/sync/v1/devices", "/account/recovery-device", "/sync/v1/setup/enrol":
            return json(#"{"deviceId":"\#(deviceId.uuidString)","expiresAt":"2027-02-14T08:00:00+00:00"}"#)
        default:
            return (204, [:], Data())
        }
    }

    private func json(_ text: String, _ headers: [String: String] = [:]) -> (Int, [String: String], Data) {
        (200, headers, Data(text.utf8))
    }
}
