import CryptoKit
import Foundation
@testable import VitalStreamKit

/// Derives a wrap's key-encryption key and AAD from vector fields, and judges the `must_fail` cases.
struct WrapInputs: Equatable {
    enum MustFailResult {
        case refused
        case differs
        case matches
        case needsMissingPrimitive
    }

    let kek: Data
    let aad: Data

    static func derive(kind: String, fields: JSON) throws -> WrapInputs {
        switch kind {
        case "passphrase":
            return try passphrase(fields)
        case "recovery":
            return try recovery(fields)
        default:
            return try credential(fields)
        }
    }

    static func parameters(_ fields: JSON) throws -> KdfParameters {
        KdfParameters(memoryKiB: try fields["memory_kib"].int64, iterations: try fields["iterations"].int64,
                      parallelism: try fields["parallelism"].int64)
    }

    static func rootSealAAD(_ fields: JSON) throws -> Data {
        try RootSealAAD(userId: try fields["user_id"].uuid, keyEpoch: try fields["key_epoch"].int64,
                        target: try fields["target"].string, groupEpoch: try fields["group_epoch"].int64).encoded()
    }

    static func mustFailResult(_ item: JSON, vector: JSON) throws -> MustFailResult {
        let change = item["change"]
        switch try item["wrap"].string {
        case "passphrase":
            return try passphraseResult(vector["passphrase_wrap"], change: change)
        case "passphrase_as_recovery":
            let original = vector["passphrase_wrap"]
            let asRecovery = try recovery(merged(original, change))
            return asRecovery == (try passphrase(original)) ? .matches : .differs
        case "recovery", "credential":
            let kind = try item["wrap"].string
            let original = vector[kind + "_wrap"]
            let changed = try derive(kind: kind, fields: merged(original, change))
            return changed == (try derive(kind: kind, fields: original)) ? .matches : .differs
        default:
            let original = try vector["root_seals"].array[try item["wrap"].string == "identity_seal" ? 0 : 1]
            return try rootSealAAD(merged(original, change)) == (try rootSealAAD(original)) ? .matches : .differs
        }
    }

    private static func passphraseResult(_ original: JSON, change: JSON) throws -> MustFailResult {
        let fields = merged(original, change)
        do {
            try parameters(fields).ensureAllowed()
            try PassphraseEncoding.ensureSalt(try fields["salt"].hex)
        } catch VS1Error.kdfOutOfRange {
            return .refused
        }
        if !change["passphrase"].isNull || !change["ciphertext"].isNull {
            return .needsMissingPrimitive
        }
        return try passphrase(fields) == (try passphrase(original)) ? .matches : .differs
    }

    private static func passphrase(_ fields: JSON) throws -> WrapInputs {
        let kek = try KEKDerivation.passphraseKEK(argon2Output: SymmetricKey(data: try fields["argon2_output"].hex),
                                                  pepper: try fields["pepper"].hex, wrapId: try fields["wrap_id"].uuid)
        let aad = try aad(fields, kind: WrapAAD.passphraseKind, target: WrapAAD.rootTarget, groupEpoch: 0,
                          kdf: try parameters(fields).field(), pepperId: try fields["pepper_id"].string)
        return WrapInputs(kek: kek.withUnsafeBytes { Data($0) }, aad: aad)
    }

    private static func recovery(_ fields: JSON) throws -> WrapInputs {
        let kek = try KEKDerivation.recoveryKEK(code: try RecoveryCode(bytes: try fields["code"].hex),
                                                wrapId: try fields["wrap_id"].uuid)
        let aad = try aad(fields, kind: WrapAAD.recoveryKind, target: WrapAAD.rootTarget, groupEpoch: 0,
                          kdf: try KdfParameters.hkdfField(), pepperId: "")
        return WrapInputs(kek: kek.withUnsafeBytes { Data($0) }, aad: aad)
    }

    private static func credential(_ fields: JSON) throws -> WrapInputs {
        let kek = try KEKDerivation.credentialKEK(secret: SymmetricKey(data: try fields["secret"].hex),
                                                  credentialId: try fields["credential_id"].uuid)
        let aad = try aad(fields, kind: WrapAAD.credentialKind, target: try fields["group"].string,
                          groupEpoch: try fields["group_epoch"].int64, kdf: try KdfParameters.hkdfField(), pepperId: "")
        return WrapInputs(kek: kek.withUnsafeBytes { Data($0) }, aad: aad)
    }

    private static func aad(
        _ fields: JSON, kind: String, target: String, groupEpoch: Int64, kdf: Data, pepperId: String
    ) throws -> Data {
        try WrapAAD(userId: try fields["user_id"].uuid, wrapId: try fields["wrap_id"].uuid, kind: kind,
                    keyEpoch: try fields["key_epoch"].int64, target: target, groupEpoch: groupEpoch,
                    kdfField: kdf, pepperId: pepperId).encoded()
    }

    private static func merged(_ base: JSON, _ change: JSON) -> JSON {
        var fields = base.value as? [String: Any] ?? [:]
        for (key, value) in change.value as? [String: Any] ?? [:] {
            fields[key] = value
        }
        return JSON(fields)
    }
}
