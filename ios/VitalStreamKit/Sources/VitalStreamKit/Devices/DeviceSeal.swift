import CryptoKit
import Foundation

/// Opens payloads the server sealed to this device's X25519 key (write-queue items): HPKE base mode, empty AAD,
/// `info` from `DeviceSealContext`. The caller passes its own user and device ids, never ones taken from the item.
public enum DeviceSeal {
    public static func open(
        _ sealed: HPKESealed,
        deviceKey: Curve25519.KeyAgreement.PrivateKey,
        context: DeviceSealContext
    ) throws -> Data {
        try VS1HPKE.open(sealed, with: deviceKey, info: try context.hpkeInfo())
    }
}
