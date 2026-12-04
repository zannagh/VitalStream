import CryptoKit
import Foundation

@testable import VitalStreamKit

/// One account with one phone and an empty slot, and the calls the app will make, the owner answering every question.
struct SignerHarness {
    static let day: TimeInterval = 86_400
    static let today = Date(timeIntervalSince1970: 1_767_225_600)

    let identity = Curve25519.Signing.PrivateKey()
    let user = UUID()
    let phone = ManifestPhone(
        phoneId: UUID(), sealingKey: Curve25519.KeyAgreement.PrivateKey().publicKey.rawRepresentation,
        uploadKey: Curve25519.Signing.PrivateKey().publicKey.rawRepresentation)
    let slots: FakeManifestSlots

    init() {
        slots = FakeManifestSlots([user: PhoneManifestSlot(base: .newAccount)])
    }

    var slot: PhoneManifestSlot? {
        slots.slot(user)
    }

    func sign(
        _ manifest: PhoneManifest, _ date: Date = today, server: Date? = today, key: Curve25519.Signing.PrivateKey? = nil,
        previous: Curve25519.Signing.PrivateKey? = nil
    ) throws -> Data {
        try TimeAnswering.answering(date, server: server) { clock in
            try PhoneManifestSigner.sign(
                manifest, identityKey: key ?? identity, previousIdentityKey: previous, slots: slots, clock: clock)
        }
    }

    func confirm(_ signed: Data, _ date: Date = today) throws {
        try PhoneManifestSigner.confirm(signed, userId: user, slots: slots, now: date.addingTimeInterval(60))
    }

    func confirmed(_ manifest: PhoneManifest, _ date: Date = today, server: Date? = today) throws -> Data {
        let signed = try sign(manifest, date, server: server)
        try confirm(signed, date)
        return signed
    }

    func correct(_ date: Date) throws -> [Data] {
        try TimeAnswering.answering(date, server: date) { clock in
            try PhoneManifestSigner.correctTime(userId: user, identityKey: identity, slots: slots, clock: clock)
        }
    }

    /// The pin a second device holds after accepting `first` on first use.
    func otherDevicePin(_ first: Data, _ date: Date = today) throws -> PhoneManifestPin {
        let fingerprint = try Fingerprint.of(identity.publicKey.rawRepresentation, role: .phoneIdentity)
        let firstUse = PhoneManifestFirstUse(userId: user, identityFingerprint: fingerprint, minKeyEpoch: 1, minCounter: 1)
        return try PhoneManifestSteps.firstUse(first, firstUse, now: date.addingTimeInterval(60)).pin
    }

    func genesis() -> PhoneManifest {
        manifest(1, Data(), .genesis)
    }

    func next(_ signed: Data, grants: Int = 0) throws -> PhoneManifest {
        let counter = try SignedPhoneManifest(parsing: signed).manifest.counter + 1
        return manifest(counter, Data(SHA256.hash(data: signed)), .none, grants: grants)
    }

    func manifest(
        _ counter: Int64, _ previous: Data, _ change: KeyChangeKind, key: Curve25519.Signing.PrivateKey? = nil, epoch: Int64 = 1,
        grants: Int = 0, phone: ManifestPhone? = nil
    ) -> PhoneManifest {
        PhoneManifest(
            userId: user, keyEpoch: epoch, counter: counter, signedAtMs: 1, previousHash: previous, change: change,
            identityKey: (key ?? identity).publicKey.rawRepresentation, signingPhoneId: self.phone.phoneId,
            phones: [phone ?? self.phone], groups: [],
            grants: (0..<grants).map { _ in ManifestGrant(grantId: UUID(), hash: Data(count: 32)) })
    }

    static func counter(_ signed: Data) throws -> Int64 {
        try SignedPhoneManifest(parsing: signed).manifest.counter
    }
}
