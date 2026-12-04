import CryptoKit
import Foundation

import Testing
@testable import VitalStreamKit

/// The signing time and the repair of a wrong one, through the signer and as another device sees it.
struct PhoneManifestTimeTests {
    private static let year: TimeInterval = 365 * 86_400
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

    private var future: Date {
        today.addingTimeInterval(10 * Self.year)
    }

    @Test func theOwnerIsAskedWithTheDateAndNothingIsStoredBefore() throws {
        let asked = PhoneManifestSigningError.askOwner(atMs: ms(today), [.noLast, .serverMissing])
        #expect(throws: asked) { try sign(genesis(), SigningClock(now: today, server: nil)) }
        let onlyOne = OwnerTimeConfirmation(purpose: .signing, shownAtMs: ms(today), reasons: [.noLast], confirmedAtMs: ms(today))
        #expect(throws: asked) { try sign(genesis(), SigningClock(now: today, server: nil, confirmation: onlyOne)) }
        let stale = OwnerTimeConfirmation(purpose: .signing, shownAtMs: ms(today), reasons: [.noLast, .serverMissing],
                                          confirmedAtMs: ms(today) - 600_001)
        #expect(throws: asked) { try sign(genesis(), SigningClock(now: today, server: nil, confirmation: stale)) }
        #expect(slots.slot(user)?.unconfirmed == [])
        _ = try sign(genesis(), yes(today, [.noLast, .serverMissing], server: nil))
    }

    @Test func aWrongServerTimeCausesAQuestionAndNeverSetsTheDate() throws {
        let first = try confirmed(genesis(), today)
        #expect(throws: PhoneManifestSigningError.askOwner(atMs: ms(today), [.serverDiffers])) {
            try sign(next(first, 2), SigningClock(now: today, server: future))
        }
        let signed = try sign(next(first, 2), yes(today, [.serverDiffers], server: future))
        #expect(try SignedPhoneManifest(parsing: signed).manifest.signedAtMs == ms(today))
    }

    @Test func aPhoneWithNoUsableClockSignsNothing() throws {
        for date in [Date(timeIntervalSince1970: 0), Date(timeIntervalSince1970: -5), Date(timeIntervalSince1970: .infinity)] {
            #expect(throws: PhoneManifestSigningError.clockUnusable) { try sign(genesis(), SigningClock(now: date, server: today)) }
        }
    }

    @Test func afterAFutureManifestOnlyACorrectionIsSigned() throws {
        let first = try confirmed(genesis(), today)
        let second = try confirmed(next(first, 2), future)
        #expect(throws: PhoneManifestSigningError.needsCorrection) { try sign(next(second, 3), yes(today, [])) }
        let run = try correct(fix(today))
        #expect(run.count == 1)
        try PhoneManifestSigner.confirm(run[0], userId: user, slots: slots, now: today)
        _ = try sign(next(run[0], 4), yes(today, []))
    }

    @Test func aCorrectionAlwaysAsksTheOwner() throws {
        let first = try confirmed(genesis(), today)
        _ = try confirmed(next(first, 2), future)
        #expect(throws: PhoneManifestSigningError.askOwner(atMs: ms(today), [])) { try correct(SigningClock(now: today, server: today)) }
        #expect(throws: PhoneManifestSigningError.askOwner(atMs: ms(today), [.serverMissing])) {
            try correct(SigningClock(now: today, server: nil, confirmation: fix(today).confirmation))
        }
        #expect(throws: PhoneManifestSigningError.askOwner(atMs: ms(today), [])) { try correct(yes(today, [])) }
        #expect(slots.slot(user)?.unconfirmed == [])
    }

    /// An honest server refuses a future manifest, so it is never confirmed. The correction goes out together with it.
    @Test func aFutureManifestThatStillWaitsIsCorrectedToo() throws {
        let first = try confirmed(genesis(), today)
        let waiting = try sign(next(first, 2), yes(future, [.longAgo]))
        let other = try otherDevicePin(first)
        let run = try correct(fix(today))
        #expect(run.first == waiting)
        #expect(run.count == 2)
        #expect(try correct(fix(today)) == run)
        let seen = try PhoneManifestCorrections.verify(run, against: other, now: today)
        #expect(seen.lastGoodAtMs == ms(today))
        try PhoneManifestSigner.confirm(run[1], userId: user, slots: slots, now: today)
        #expect(slots.slot(user)?.base == .confirmed(seen.pendingPin.confirmedByOwner()))
    }

    @Test func aFutureFirstManifestIsCorrectedBeforeTheServerTakesIt() throws {
        _ = try sign(genesis(), yes(future, [.noLast]))
        let run = try correct(fix(today))
        #expect(run.count == 2)
        try PhoneManifestSigner.confirm(run[1], userId: user, slots: slots, now: today)
        _ = try sign(next(run[1], 3), yes(today, []))
    }

    @Test func nothingIsCorrectedWithoutAFutureManifest() throws {
        #expect(throws: PhoneManifestSigningError.nothingToCorrect) { try correct(fix(today)) }
        _ = try confirmed(genesis(), today)
        #expect(throws: PhoneManifestSigningError.nothingToCorrect) { try correct(fix(today)) }
    }

    @Test func severalFutureManifestsAreCorrectedAtOnce() throws {
        var last = try confirmed(genesis(), today)
        let other = try otherDevicePin(last)
        var run: [Data] = []
        for counter in 2...4 {
            last = try confirmed(next(last, Int64(counter)), future.addingTimeInterval(TimeInterval(counter)))
            run.append(last)
        }
        run += try correct(fix(today))
        #expect(try PhoneManifestCorrections.verify(run, against: other, now: today).steps.count == 4)
        #expect(throws: PhoneManifestRefusal.clockAhead) { try PhoneManifestVerifier.verify(run[0], against: other, now: today) }
    }

    private func otherDevicePin(_ first: Data) throws -> PhoneManifestPin {
        let fingerprint = try Fingerprint.of(identity.publicKey.rawRepresentation, role: .phoneIdentity)
        let firstUse = PhoneManifestFirstUse(userId: user, identityFingerprint: fingerprint, minKeyEpoch: 1, minCounter: 1)
        return try #require(try PhoneManifestVerifier.verifyFirstUse(first, firstUse, now: today).pin)
    }

    private func correct(_ clock: SigningClock) throws -> [Data] {
        try PhoneManifestSigner.correctTime(userId: user, identityKey: identity, slots: slots, clock: clock)
    }

    private func sign(_ manifest: PhoneManifest, _ clock: SigningClock) throws -> Data {
        try PhoneManifestSigner.sign(manifest, identityKey: identity, slots: slots, clock: clock)
    }

    private func confirmed(_ manifest: PhoneManifest, _ date: Date) throws -> Data {
        let signed = try sign(manifest, yes(date, [.noLast, .longAgo]))
        try PhoneManifestSigner.confirm(signed, userId: user, slots: slots, now: date)
        return signed
    }

    private func yes(_ date: Date, _ reasons: [SigningTimeReason]) -> SigningClock {
        yes(date, reasons, server: date)
    }

    private func yes(
        _ date: Date, _ reasons: [SigningTimeReason], server: Date?, purpose: OwnerTimeConfirmation.Purpose = .signing,
        shown: Date? = nil
    ) -> SigningClock {
        let confirmation = OwnerTimeConfirmation(purpose: purpose, shownAtMs: ms(shown ?? date), reasons: reasons, confirmedAtMs: ms(date))
        return SigningClock(now: date, server: server, confirmation: confirmation)
    }

    private func fix(_ date: Date, _ reasons: [SigningTimeReason] = [], server: Date? = nil) -> SigningClock {
        yes(date, reasons, server: server ?? date, purpose: .correction)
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
