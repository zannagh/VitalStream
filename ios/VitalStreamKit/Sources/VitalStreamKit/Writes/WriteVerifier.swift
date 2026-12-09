import CryptoKit
import Foundation

/// Every check the phone makes of a queue item before the owner sees it, in this order: signature (over the phone's own
/// user and device id), expiry, payload open and match, the phone's own allow-list and tiers, value ranges and times.
/// Replay is the caller's, through the ledger. The server cannot enforce any of this: whoever writes its database can
/// hand out altered or old rows.
public struct WriteVerifier: Sendable {
    /// How far back and ahead a sample may start: 30 days back, one day ahead.
    static let startsAtEarliest: TimeInterval = 30 * 86400
    static let startsAtLatest: TimeInterval = 86400
    /// 14 days and five minutes of clock skew, in milliseconds.
    static let longestLife: Int64 = 14 * 86_400_000 + 300_000

    /// Under phone keys: the client's write grant and signature, checked against this phone's own grants.
    private func clientKey(_ item: QueuedWrite, payload: WritePayload, context: WriteContext) throws(WriteRejection) -> String? {
        guard let trust = context.phoneGrants else { return nil }
        let key = try ClientWriteCheck.check(item, payload: payload, userId: context.userId, trust: trust, nowMs: nowMs())
        return "\(item.credentialId.uuidString)/\(key)"
    }

    private let deviceKey: @Sendable () -> Curve25519.KeyAgreement.PrivateKey?
    private let now: @Sendable () -> Date

    /// `deviceKey` is read for each item, so a pairing made after the app started is used.
    public init(
        deviceKey: @escaping @Sendable () -> Curve25519.KeyAgreement.PrivateKey?,
        now: @escaping @Sendable () -> Date = { Date() }
    ) {
        self.deviceKey = deviceKey
        self.now = now
    }

    /// Whether the item's expiry has passed by this phone's clock.
    public func isExpired(_ item: QueuedWrite) -> Bool {
        item.expiresAtMs <= nowMs()
    }

    private func nowMs() -> Int64 {
        Int64(now().timeIntervalSince1970 * 1000)
    }

    /// The checked item, or why it is refused. `isConfirmed` says whether the app itself recorded a confirmed write of
    /// this credential, type and operation (the signed `auto` and `first_use` are hints; this decides).
    public func verify(
        _ item: QueuedWrite, context: WriteContext, isConfirmed: (UUID, String, String) -> Bool
    ) throws(WriteRejection) -> VerifiedWrite {
        let payload = try open(item, context: context)
        let client = try clientKey(item, payload: payload, context: context)
        let tier = try localTier(of: item)
        guard WriteItem.confirmations.contains(item.confirmation),
              tier == .standard || item.confirmation == "every"
        else {
            throw .notAllowed
        }
        let action = try action(of: payload, for: item)
        let every = item.confirmation == "every"
        let known = isConfirmed(item.credentialId, item.type, item.operation)
        return VerifiedWrite(
            id: item.id, credentialId: item.credentialId, consumer: payload.consumer, type: item.type, tier: tier,
            expiresAtMs: item.expiresAtMs, needsConfirmation: tier == .restricted || every || !known, action: action,
            clientKey: client, clientKeyUntilMs: item.clientSignedAtMs.map { $0 + Self.longestLife })
    }

    /// Signature, expiry, and the payload opened and matched to the signed fields.
    private func open(_ item: QueuedWrite, context: WriteContext) throws(WriteRejection) -> WritePayload {
        let signed = WriteItem(
            writeId: item.id, userId: context.userId, deviceId: context.deviceId, credentialId: item.credentialId,
            operation: item.operation, type: item.type, tier: item.tier, confirmation: item.confirmation,
            payloadHash: WriteItemSignature.payloadHash(encapsulatedKey: item.hpkeEnc, ciphertext: item.ciphertext),
            expiresAtMs: item.expiresAtMs)
        guard WriteItemSignature.isValid(item.signature, for: signed, queueSigningKey: context.queueSigningKey) else {
            throw .badSignature
        }
        // No real item lives longer than 14 days; a far expiry would keep a replayed row alive.
        guard !isExpired(item), item.expiresAtMs <= nowMs() + Self.longestLife else {
            throw .notAllowed
        }
        guard let deviceKey = deviceKey() else {
            throw .unavailable
        }
        let payload: WritePayload
        do {
            let sealed = HPKESealed(encapsulatedKey: item.hpkeEnc, ciphertext: item.ciphertext)
            let seal = DeviceSealContext(userId: context.userId, deviceId: context.deviceId, itemId: item.id)
            payload = try WritePayload.decode(
                try PayloadPadding.unpad(try DeviceSeal.open(sealed, deviceKey: deviceKey, context: seal)))
        } catch {
            throw .badSignature
        }
        guard payload.writeId == item.id, payload.op == item.operation, payload.type == item.type,
              payload.credentialId == item.credentialId
        else {
            throw .badSignature
        }
        return payload
    }

    /// The phone's own tier of the type. A blocked or unlisted type is refused, and so is an item that signs a weaker
    /// tier than the phone's table.
    private func localTier(of item: QueuedWrite) throws(WriteRejection) -> WriteTier {
        let local = WriteTier.of(item.type)
        guard local != .blocked, WritableTypes.entry(for: item.type) != nil,
              let signed = WriteTier(wire: item.tier), signed >= local
        else {
            throw .notAllowed
        }
        return max(signed, local)
    }

    private func action(of payload: WritePayload, for item: QueuedWrite) throws(WriteRejection) -> VerifiedWrite.Action {
        switch payload.op {
        case "delete":
            guard let target = payload.sampleUuid else {
                throw .notAllowed
            }
            return .delete(target: target)
        case "create":
            return try create(payload)
        default:
            throw .notAllowed
        }
    }

    private func create(_ payload: WritePayload) throws(WriteRejection) -> VerifiedWrite.Action {
        guard let entry = WritableTypes.entry(for: payload.type), let value = payload.value,
              let startUs = payload.startUs, let endUs = payload.endUs,
              entry.accepts(value: value, unit: payload.unit, startUs: startUs, endUs: endUs),
              // Never guessed: a wrong cycle start would corrupt the owner's cycle data.
              entry.accepts(cycleStart: payload.cycleStart, value: value)
        else {
            throw .notAllowed
        }
        let start = Date(timeIntervalSince1970: Double(startUs) / 1_000_000)
        let current = now()
        guard start >= current.addingTimeInterval(-Self.startsAtEarliest),
              start <= current.addingTimeInterval(Self.startsAtLatest)
        else {
            throw .notAllowed
        }
        return .create(value: value, unit: payload.unit, start: start,
                       end: Date(timeIntervalSince1970: Double(endUs) / 1_000_000), cycleStart: payload.cycleStart.map { $0 == 1 })
    }
}
