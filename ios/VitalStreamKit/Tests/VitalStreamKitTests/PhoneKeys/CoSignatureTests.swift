import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// The phone's co-signature on a routine rotation: with it, a device that pinned this phone takes the rotation as only
/// told to the owner; without it, or by another key, not.
struct CoSignatureTests {
    private let vector: JSON

    init() throws {
        vector = try VectorFile.load("vs1/phone-manifest.json")
    }

    @Test func theRotationCoSignedByThePinnedPhoneIsOnlyTold() throws {
        let check = try named("rotation keeping the phone id with new keys, not co-signed")
        let signed = try check["signed"].hex
        let pin = try PhoneManifestReader.pin(check["pin"])
        let uploadKey = try Curve25519.Signing.PrivateKey(rawRepresentation: Data((0x70..<0x90).map { UInt8($0) }))
        #expect(uploadKey.publicKey.rawRepresentation == pin.phone.uploadKey)
        let now = Date(timeIntervalSince1970: Double(try vector["now_unix"].int64))

        #expect(try PhoneManifestVerifier.verify(signed, against: pin, now: now).outcome == .needsConfirmation)
        let coSigned = try SignedPhoneManifest.coSigned(signed, uploadKey: uploadKey)
        #expect(try PhoneManifestVerifier.verify(coSigned, against: pin, now: now).outcome == .identityRotated)
        let byOther = try SignedPhoneManifest.coSigned(signed, uploadKey: Curve25519.Signing.PrivateKey())
        #expect(throws: PhoneManifestRefusal.badCoSignature) { try PhoneManifestVerifier.verify(byOther, against: pin, now: now) }
        #expect(throws: PhoneManifestRefusal.malformed) { try SignedPhoneManifest.coSigned(coSigned, uploadKey: uploadKey) }
        let notRotation = try vector["manifests"].array[1]["signed"].hex
        #expect(throws: PhoneManifestRefusal.malformed) { try SignedPhoneManifest.coSigned(notRotation, uploadKey: uploadKey) }
    }

    private func named(_ name: String) throws -> JSON {
        try #require(try vector["checks"].array.first { try $0["name"].string == name })
    }
}
