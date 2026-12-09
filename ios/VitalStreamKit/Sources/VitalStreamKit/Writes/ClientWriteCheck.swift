import CryptoKit
import Foundation

/// The checks a write on an account whose phone holds the keys must pass on the phone, after the queue item's own
/// (docs/phone-keys.md): it carries a write grant this phone signed, for this credential, at its key epoch, that its newest
/// manifest lists and that covers the type's group; and the client's signature, dated within the write's life and not
/// ahead of the clock, verifies with the grant's key over the write exactly as the phone decrypted it. The client's
/// idempotency key is returned, so the ledger can refuse the same write handed out again under another id.
enum ClientWriteCheck {
    static func check(
        _ item: QueuedWrite, payload: WritePayload, userId: UUID, trust: PhoneWriteTrust, nowMs: Int64
    ) throws(WriteRejection) -> String {
        guard let signature = item.clientSignature, let signedAtMs = item.clientSignedAtMs, let signedGrant = item.clientGrant,
              let key = payload.idempotencyKey
        else {
            throw .badSignature
        }
        // The message is built from the payload's credential id: it must be the item's, which the grant is checked against,
        // here and not only in the item's own checks.
        guard payload.credentialId == item.credentialId else {
            throw .badSignature
        }
        guard let grant = try? CredentialGrant.verify(signedGrant, userId: userId, identityKey: trust.identityKey, nowMs: nowMs),
              grant.isWrite, grant.credentialId == item.credentialId, grant.keyEpoch == trust.keyEpoch,
              trust.grants.contains(ManifestGrant(grantId: grant.grantId, hash: Data(SHA256.hash(data: signedGrant)))),
              let group = VS1TypeGroups.group(of: item.type), grant.groups.contains(where: { $0.group == group })
        else {
            throw .notAllowed
        }
        guard signedAtMs <= nowMs + ClientWriteSignature.aheadMs, signedAtMs >= nowMs - WriteVerifier.longestLife,
              let message = message(payload, userId: userId, key: key, signedAtMs: signedAtMs),
              Ed25519Signature.isValid(signature, of: message, publicKey: grant.receiverKey)
        else {
            throw .badSignature
        }
        return key
    }

    private static func message(_ payload: WritePayload, userId: UUID, key: String, signedAtMs: Int64) -> Data? {
        switch payload.op {
        case "create":
            guard let startUs = payload.startUs, let endUs = payload.endUs, let value = payload.value else { return nil }
            return ClientWriteSignature.createMessage(
                userId: userId, credentialId: payload.credentialId, idempotencyKey: key, type: payload.type, startUs: startUs,
                endUs: endUs, value: value, unit: payload.unit, cycleStart: payload.cycleStart.map { $0 == 1 }, signedAtMs: signedAtMs)
        case "delete":
            guard let sample = payload.sampleUuid else { return nil }
            return ClientWriteSignature.deleteMessage(
                userId: userId, credentialId: payload.credentialId, idempotencyKey: key, sampleUuid: sample, signedAtMs: signedAtMs)
        default:
            return nil
        }
    }
}
