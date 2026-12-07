import CryptoKit
import Foundation

/// The recovery code's verifier: `HKDF-SHA256(ikm = code, salt = none, info = canon("VS1", "recovery-verify", 2,
/// user_id, recovery_id), 32)`. The phone gives it to the server, which keeps it instead of the code, so it can let one
/// recovery through a freeze. Its own label: it never equals a key that opens the recovery seal.
enum RecoveryVerifier {
    static let codeSize = 20

    static func derive(code: Data, userId: UUID, recoveryId: UUID) throws -> Data {
        guard code.count == codeSize else {
            throw VS1Error.invalidSecret
        }
        let info = try CanonWriter.encode { writer in
            try writer.add(VS1.name)
            try writer.add(VS1.recoveryVerifierLabel)
            try writer.add(PhoneManifest.version)
            try writer.add(userId)
            try writer.add(recoveryId)
        }
        let key = HKDF<SHA256>.deriveKey(inputKeyMaterial: SymmetricKey(data: code), info: info, outputByteCount: 32)
        return key.withUnsafeBytes { Data($0) }
    }
}
