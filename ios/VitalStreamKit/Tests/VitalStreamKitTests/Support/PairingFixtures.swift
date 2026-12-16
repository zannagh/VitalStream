import Foundation
@testable import VitalStreamKit

enum PairingFixtures {
    static let now = Date(timeIntervalSince1970: 1_800_000_000)
    static let identity = String(repeating: "ab", count: 32)
    static let queueSigning = String(repeating: "cd", count: 32)

    /// A setup QR's JSON for `server`, as the setup page shows it.
    static func setupQR(server: String, account: UUID = UUID(), code: String = "wcLDxMXGx8jJysvMzc7P0A") -> String {
        let fields: [String: Any] = [
            "v": 1, "type": "vs-setup", "server": server, "account": account.uuidString.lowercased(),
            "code": code, "qsk": queueSigning,
        ]
        return String(decoding: try! JSONSerialization.data(withJSONObject: fields), as: UTF8.self)
    }

    /// The JSON of an earlier version's pairing QR, which the app no longer takes.
    static func retiredPairingQR(server: String) -> String {
        """
        {"serverUrl":"\(server)","code":"c0de-_A","expiresAt":"2027-01-15T08:10:00.1234567+00:00",\
        "identityKeyFingerprint":"\(identity)","queueSigningKeyFingerprint":"\(queueSigning)"}
        """
    }

    /// A paired store with a known secret.
    static func paired(_ server: URL, secret: DeviceSecret, accountId: UUID? = nil) throws -> InMemoryCredentialStore {
        let store = InMemoryCredentialStore()
        let record = PairingRecord(
            server: ServerAddress(server.absoluteString)!,
            deviceId: UUID(),
            identityKeyFingerprint: Data(repeating: 1, count: 32),
            queueSigningKeyFingerprint: Data(repeating: 2, count: 32),
            pairedAt: now,
            accountId: accountId
        )
        try store.save(Data(repeating: 9, count: 32), in: .deviceKey)
        try store.save(secret.bytes, in: .deviceSecret)
        try store.save(try JSONEncoder().encode(record), in: .pairing)
        return store
    }
}
