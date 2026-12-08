import CryptoKit
import Foundation

/// The pinned phone's handoff of its keys to a new phone: an Ed25519 signature with its upload key over
/// `canon("VS1", "phone-handoff", 2, account, handoff id, new device id, new upload key, SHA-256(canon(enc, ciphertext)), atMs)`
/// (vector `vs1/phone-handoff.json`). The new device and its upload key come from the new phone's QR code, which the owner
/// compared on this phone.
enum PhoneHandoffSignature {
    static func message(
        userId: UUID, handoffId: UUID, toDeviceId: UUID, toUploadKey: Data, enc: Data, ciphertext: Data, atMs: Int64
    ) throws -> Data {
        let sealed = try CanonWriter.encode { writer in
            try writer.add(enc)
            try writer.add(ciphertext)
        }
        return try CanonWriter.encode { writer in
            try writer.add(VS1.name)
            try writer.add(VS1.phoneHandoffLabel)
            try writer.add(PhoneManifest.version)
            try writer.add(userId)
            try writer.add(handoffId)
            try writer.add(toDeviceId)
            try writer.add(toUploadKey)
            try writer.add(Data(SHA256.hash(data: sealed)))
            try writer.add(atMs)
        }
    }
}
