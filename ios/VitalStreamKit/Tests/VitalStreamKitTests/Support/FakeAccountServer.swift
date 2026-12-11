import Foundation
@testable import VitalStreamKit

/// The enrollment routes (pairing, setup, recovery device), with every status overridable by path.
final class FakeAccountServer: Sendable {
    let answers = Locked<[String: Int]>([:])
    let deviceId = UUID()

    func answer(_ request: URLRequest) -> (Int, [String: String], Data) {
        let path = request.url?.path() ?? ""
        let override = answers.withLock { $0[path] }
        if let override {
            return (override, [:], Data())
        }
        switch path {
        case "/sync/v1/devices", "/sync/v1/recovery/enrol", "/sync/v1/setup/enrol":
            return json(#"{"deviceId":"\#(deviceId.uuidString)","expiresAt":"2027-02-14T08:00:00+00:00"}"#)
        default:
            return (204, [:], Data())
        }
    }

    private func json(_ text: String) -> (Int, [String: String], Data) {
        (200, [:], Data(text.utf8))
    }
}
