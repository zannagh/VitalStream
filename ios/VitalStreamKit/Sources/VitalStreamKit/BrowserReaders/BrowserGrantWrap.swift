import CryptoKit
import Foundation

/// A group key sealed to a browser key, as the phone sends it: HPKE with the `receiver-wrap` info and the grant id in
/// place of a credential id, so the browser opens it as an API reader opens its keys.
public struct BrowserGrantWrap: Encodable, Equatable, Sendable {
    public let wrapId: UUID
    public let group: String
    public let groupEpoch: Int64
    public let enc: Data
    public let ciphertext: Data

    static func info(userId: UUID, wrapId: UUID, grantId: UUID, keyEpoch: Int64, group: String, groupEpoch: Int64) throws -> Data {
        try CanonWriter.encode { writer in
            try writer.add(VS1.name)
            try writer.add("receiver-wrap")
            try writer.add(userId)
            try writer.add(wrapId)
            try writer.add(grantId)
            try writer.add(keyEpoch)
            try writer.addASCII(group)
            try writer.add(groupEpoch)
        }
    }

    static func seal(
        _ groupKey: Curve25519.KeyAgreement.PrivateKey, for grant: BrowserGrant, group: String, groupEpoch: Int64, wrapId: UUID = UUID()
    ) throws -> BrowserGrantWrap {
        let receiver = try Curve25519.KeyAgreement.PublicKey(rawRepresentation: grant.receiverKey)
        let info = try info(userId: grant.userId, wrapId: wrapId, grantId: grant.grantId, keyEpoch: grant.keyEpoch, group: group, groupEpoch: groupEpoch)
        // Not wiped here: rawRepresentation can share CryptoKit's own storage, and wiping it would destroy the key.
        let sealed = try VS1HPKE.seal(groupKey.rawRepresentation, to: receiver, info: info)
        return BrowserGrantWrap(wrapId: wrapId, group: group, groupEpoch: groupEpoch, enc: sealed.encapsulatedKey, ciphertext: sealed.ciphertext)
    }

    /// A group key sealed for a credential grant: the credential's id stands in the info, as in the server's own wraps of
    /// API credentials, so the client opens it unchanged.
    static func seal(
        _ groupKey: Curve25519.KeyAgreement.PrivateKey, for grant: CredentialGrant, group: String, groupEpoch: Int64, wrapId: UUID = UUID()
    ) throws -> BrowserGrantWrap {
        let receiver = try Curve25519.KeyAgreement.PublicKey(rawRepresentation: grant.receiverKey)
        let info = try info(
            userId: grant.userId, wrapId: wrapId, grantId: grant.credentialId, keyEpoch: grant.keyEpoch, group: group, groupEpoch: groupEpoch)
        let sealed = try VS1HPKE.seal(groupKey.rawRepresentation, to: receiver, info: info)
        return BrowserGrantWrap(wrapId: wrapId, group: group, groupEpoch: groupEpoch, enc: sealed.encapsulatedKey, ciphertext: sealed.ciphertext)
    }
}
