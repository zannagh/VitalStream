import CryptoKit
import Foundation

import Testing
@testable import VitalStreamKit

/// The owner's "yes" counts for one purpose and 10 minutes, and the signer stops before a run grows past repair.
struct PhoneManifestTimeGuardTests {
    private static let day: TimeInterval = 86_400
    private let today = Date(timeIntervalSince1970: 1_767_225_600)
    private let identity = Curve25519.Signing.PrivateKey()
    private let user = UUID()
    private let phone = ManifestPhone(
        phoneId: UUID(), sealingKey: Curve25519.KeyAgreement.PrivateKey().publicKey.rawRepresentation,
        uploadKey: Curve25519.Signing.PrivateKey().publicKey.rawRepresentation)
    private let slots: FakeManifestSlots

    init() {
        slots = FakeManifestSlots([user: PhoneManifestSlot(base: .newAccount)])
    }

    @Test func aYesCountsForItsPurposeDateAndTenMinutesOnly() {
        let yes = OwnerTimeConfirmation(purpose: .signing, shownAtMs: 5_000_000, reasons: [.longAgo], confirmedAtMs: 1_000_000)
        #expect(yes.covers(.signing, atMs: 5_000_000, [.longAgo], nowMs: 1_600_000))
        #expect(!yes.covers(.correction, atMs: 5_000_000, [.longAgo], nowMs: 1_000_000))
        #expect(!yes.covers(.signing, atMs: 5_000_001, [.longAgo], nowMs: 1_000_000))
        #expect(!yes.covers(.signing, atMs: 5_000_000, [.longAgo, .serverMissing], nowMs: 1_000_000))
        #expect(!yes.covers(.signing, atMs: 5_000_000, [.longAgo], nowMs: 1_600_001))
        #expect(!yes.covers(.signing, atMs: 5_000_000, [.longAgo], nowMs: 999_999))
    }

    /// The date shown can stay the same (the last manifest's), but the yes still runs out by the device's clock.
    @Test func aYesForALaterLastTimeStillRunsOut() throws {
        let first = try confirmed(genesis(), today)
        let slow = today.addingTimeInterval(-3600)
        let shown = OwnerTimeConfirmation(purpose: .signing, shownAtMs: ms(today), reasons: [.serverDiffers], confirmedAtMs: ms(slow))
        let later = slow.addingTimeInterval(601)
        #expect(throws: PhoneManifestSigningError.askOwner(atMs: ms(today), [.serverDiffers])) {
            try sign(next(first, 2), SigningClock(now: later, server: today, confirmation: shown))
        }
    }

    @Test func aSeventeenthFutureManifestIsNotSigned() throws {
        var last = try confirmed(genesis(), today)
        let future = today.addingTimeInterval(3650 * Self.day)
        for counter in 2...17 {
            last = try confirmed(next(last, Int64(counter)), future, server: today)
        }
        #expect(throws: PhoneManifestSigningError.tooManyFuture) { try sign(next(last, 18), yes(future, [.serverDiffers], server: today)) }
        #expect(slots.slot(user)?.unconfirmed == [])
        _ = try PhoneManifestSigner.correctTime(
            userId: user, identityKey: identity, slots: slots,
            clock: SigningClock(now: today, server: today, confirmation: OwnerTimeConfirmation(
                purpose: .correction, shownAtMs: ms(today), reasons: [], confirmedAtMs: ms(today))))
    }

    private func sign(_ manifest: PhoneManifest, _ clock: SigningClock) throws -> Data {
        try PhoneManifestSigner.sign(manifest, identityKey: identity, slots: slots, clock: clock)
    }

    private func confirmed(_ manifest: PhoneManifest, _ date: Date, server: Date? = nil) throws -> Data {
        let signed = try sign(manifest, yes(date, [.noLast, .longAgo, .serverDiffers], server: server ?? date))
        try PhoneManifestSigner.confirm(signed, userId: user, slots: slots, now: date)
        return signed
    }

    private func yes(_ date: Date, _ reasons: [SigningTimeReason], server: Date) -> SigningClock {
        let shown = SigningTime.decide(nowMs: ms(date), serverMs: ms(server), lastMs: slots.slot(user)?.base.lastTimeMs)
        var at = ms(date)
        if case .ask(let asked, _) = shown {
            at = asked
        }
        let confirmation = OwnerTimeConfirmation(purpose: .signing, shownAtMs: at, reasons: reasons, confirmedAtMs: ms(date))
        return SigningClock(now: date, server: server, confirmation: confirmation)
    }

    private func ms(_ date: Date) -> Int64 {
        Int64(date.timeIntervalSince1970 * 1000)
    }

    private func genesis() -> PhoneManifest {
        manifest(1, Data(), .genesis)
    }

    private func next(_ signed: Data, _ counter: Int64) -> PhoneManifest {
        manifest(counter, Data(SHA256.hash(data: signed)), .none)
    }

    private func manifest(_ counter: Int64, _ previous: Data, _ change: KeyChangeKind) -> PhoneManifest {
        PhoneManifest(
            userId: user, keyEpoch: 1, counter: counter, signedAtMs: 1, previousHash: previous, change: change,
            identityKey: identity.publicKey.rawRepresentation, signingPhoneId: phone.phoneId, phones: [phone], groups: [], grants: [])
    }
}
