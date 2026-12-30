import UIKit
import VitalStreamKit

extension PairingStore {
    /// The store on the real Keychain and the system's owner authentication.
    static func system(credentials: KeychainCredentialStore) -> PairingStore {
        PairingStore(
            credentials: credentials,
            owner: SystemOwnerAuthenticator(),
            device: DeviceDescription(model: modelIdentifier, osVersion: UIDevice.current.systemVersion),
            phoneKeys: (try? PhoneKeysFolder.url()).map { folder in
                PhoneKeysPlace(folder: folder, protectedDataAvailable: { UIApplication.shared.isProtectedDataAvailable })
            }
        )
    }

    /// Repairs an interrupted setting aside of a recovery on this iPhone, then reads the pairing.
    func loadOnThisPhone() {
        guard let folder = try? PhoneKeysFolder.url() else {
            load()
            return
        }
        load(slotFolder: folder, protectedDataAvailable: UIApplication.shared.isProtectedDataAvailable)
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
