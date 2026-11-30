import UIKit
import VitalStreamKit

extension PairingStore {
    /// The store on the real Keychain and the system's sheets.
    static func system(credentials: KeychainCredentialStore) -> PairingStore {
        PairingStore(
            credentials: credentials,
            apple: SystemAppleAuthorizer(),
            passkeys: SystemPasskeyAuthorizer(),
            owner: SystemOwnerAuthenticator(),
            device: DeviceDescription(model: modelIdentifier, osVersion: UIDevice.current.systemVersion)
        )
    }

    /// The hardware model, for example `iPhone18,1`. The person's name for the phone is not sent.
    private static var modelIdentifier: String {
        var info = utsname()
        uname(&info)
        return withUnsafeBytes(of: &info.machine) { bytes in
            String(decoding: bytes.prefix { $0 != 0 }, as: UTF8.self)
        }
    }
}
