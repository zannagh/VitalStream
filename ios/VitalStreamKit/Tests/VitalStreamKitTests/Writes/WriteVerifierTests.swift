import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

struct WriteVerifierTests {
    let fixture = WriteFixture()

    private func verify(_ item: QueuedWrite, confirmed: Bool = false) throws(WriteRejection) -> VerifiedWrite {
        try fixture.verifier.verify(item, context: fixture.context) { _, _, _ in confirmed }
    }

    private func rejection(_ spec: WriteFixture.Spec, confirmed: Bool = false) throws -> WriteRejection? {
        do {
            _ = try verify(try fixture.item(spec), confirmed: confirmed)
            return nil
        } catch let reason as WriteRejection {
            return reason
        }
    }

    @Test func aGoodStandardItemNeedsConfirmationOnFirstUseOnly() throws {
        let first = try verify(try fixture.item())
        #expect(first.needsConfirmation && first.needsOwnerAuthentication && first.tier == .standard)
        #expect(first.consumer == "Test consumer")
        #expect(try verify(try fixture.item(), confirmed: true).needsConfirmation == false)
    }

    @Test func theSignedAutoIsOnlyAHint() throws {
        var spec = WriteFixture.Spec()
        spec.confirmation = "auto"
        #expect(try verify(try fixture.item(spec)).needsConfirmation)
    }

    @Test func everyConfirmationAsksEvenAfterAConfirmedWrite() throws {
        var spec = WriteFixture.Spec()
        spec.confirmation = "every"
        let write = try verify(try fixture.item(spec), confirmed: true)
        #expect(write.needsConfirmation && write.needsOwnerAuthentication)
    }

    @Test func restrictedTypesAlwaysNeedFaceID() throws {
        var spec = WriteFixture.Spec()
        spec.type = "HKQuantityTypeIdentifierBloodGlucose"
        spec.tier = "restricted"
        spec.confirmation = "every"
        spec.value = 100
        spec.unit = "mg/dL"
        let write = try verify(try fixture.item(spec), confirmed: true)
        #expect(write.tier == .restricted && write.needsConfirmation && write.needsOwnerAuthentication)
    }

    @Test func aWeakerSignedTierThanTheLocalTableIsRefused() throws {
        var spec = WriteFixture.Spec()
        spec.type = "HKQuantityTypeIdentifierBloodGlucose"
        spec.tier = "standard"
        spec.value = 100
        spec.unit = "mg/dL"
        #expect(try rejection(spec) == .notAllowed)
    }

    @Test func aRestrictedTypeWithoutEveryConfirmationIsRefused() throws {
        var spec = WriteFixture.Spec()
        spec.type = "HKQuantityTypeIdentifierDietaryCarbohydrates"
        spec.tier = "restricted"
        spec.confirmation = "first_use"
        spec.value = 30
        spec.unit = "g"
        #expect(try rejection(spec) == .notAllowed)
    }

    @Test func aBlockedTypeIsNeverAppliedEvenWithAValidSignature() throws {
        for type in ["HKQuantityTypeIdentifierInsulinDelivery", "HKMedicationDoseEventTypeIdentifierMedicationDoseEvent"] {
            var spec = WriteFixture.Spec()
            spec.type = type
            spec.tier = "restricted"
            spec.confirmation = "every"
            #expect(try rejection(spec) == .notAllowed)
        }
    }

    @Test func aTypeOutsideTheAllowListIsRefused() throws {
        var spec = WriteFixture.Spec()
        spec.type = "HKQuantityTypeIdentifierBloodPressureSystolicNope"
        #expect(try rejection(spec) == .notAllowed)
        spec.type = "HKWorkoutTypeIdentifier"
        #expect(try rejection(spec) == .notAllowed)
    }

    @Test func aSignatureFromAnotherKeyOrForAnotherDeviceIsRefused() throws {
        let stranger = WriteFixture()
        let other = WriteContext(userId: fixture.context.userId, deviceId: UUID(), queueSigningKey: fixture.context.queueSigningKey)
        #expect(throws: WriteRejection.badSignature) { try verify(try stranger.item()) }
        #expect(throws: WriteRejection.badSignature) { try verify(try fixture.item(signedFor: other)) }
    }

    @Test func aTamperedPayloadOrSignedFieldIsRefused() throws {
        var item = try fixture.item()
        item = QueuedWrite(
            id: item.id, credentialId: item.credentialId, operation: item.operation, type: item.type, tier: item.tier,
            confirmation: item.confirmation, expiresAtMs: item.expiresAtMs + 1, hpkeEnc: item.hpkeEnc,
            ciphertext: item.ciphertext, signature: item.signature)
        #expect(throws: WriteRejection.badSignature) { try verify(item) }
    }

    @Test func aPayloadThatDisagreesWithTheSignedFieldsIsRefused() throws {
        var spec = WriteFixture.Spec()
        spec.payloadType = "HKQuantityTypeIdentifierHeight"
        #expect(try rejection(spec) == .badSignature)
        spec = WriteFixture.Spec()
        spec.payloadWriteId = UUID()
        #expect(try rejection(spec) == .badSignature)
    }

    @Test func anExpiredItemIsRefused() throws {
        var spec = WriteFixture.Spec()
        spec.expiresAtMs = Int64(WriteFixture.now.timeIntervalSince1970 * 1000) - 1
        let item = try fixture.item(spec)
        #expect(fixture.verifier.isExpired(item))
        #expect(throws: WriteRejection.notAllowed) { try verify(item) }
    }

    @Test func valuesUnitsAndTimesOutsideTheTableAreRefused() throws {
        var spec = WriteFixture.Spec()
        spec.value = 701
        #expect(try rejection(spec) == .notAllowed)
        spec = WriteFixture.Spec()
        spec.unit = "lb"
        #expect(try rejection(spec) == .notAllowed)
        for offset in [-31 * 86400.0, 2 * 86400.0] {
            spec = WriteFixture.Spec()
            spec.startOffset = offset
            #expect(try rejection(spec) == .notAllowed)
        }
    }

    @Test func aCategoryValueMustBeOneOfTheListed() throws {
        var spec = WriteFixture.Spec()
        spec.type = "HKCategoryTypeIdentifierMindfulSession"
        spec.value = 0
        spec.unit = nil
        #expect(try verify(try fixture.item(spec)).tier == .standard)
        spec.value = 3
        #expect(try rejection(spec) == .notAllowed)
    }

    @Test func aDeleteCarriesItsTarget() throws {
        var spec = WriteFixture.Spec()
        spec.op = "delete"
        let target = UUID()
        spec.sample = target
        #expect(try verify(try fixture.item(spec)).action == .delete(target: target))
    }

    @Test func hugeSignedNumbersAreRefusedNotTrapped() throws {
        var spec = WriteFixture.Spec()
        spec.type = "HKCategoryTypeIdentifierMindfulSession"
        spec.unit = nil
        spec.value = 1e30
        #expect(try rejection(spec) == .notAllowed)
        spec = WriteFixture.Spec()
        spec.startOffset = 1e12
        #expect(try rejection(spec) == .notAllowed)
    }

    @Test func anExpiryBeyondFourteenDaysIsRefused() throws {
        var spec = WriteFixture.Spec()
        let nowMs = Int64(WriteFixture.now.timeIntervalSince1970 * 1000)
        spec.expiresAtMs = nowMs + 14 * 86_400_000 + 300_000
        #expect(try rejection(spec) == nil)
        spec.expiresAtMs += 1
        #expect(try rejection(spec) == .notAllowed)
    }

    @Test func menstrualFlowIsRefusedUntilThePayloadCarriesTheCycleStart() throws {
        var spec = WriteFixture.Spec()
        spec.type = "HKCategoryTypeIdentifierMenstrualFlow"
        spec.tier = "restricted"
        spec.confirmation = "every"
        spec.value = 2
        spec.unit = nil
        #expect(try rejection(spec) == .notAllowed)
    }

    @Test func aMissingDeviceKeyIsNotADecision() throws {
        let verifier = WriteVerifier(deviceKey: { nil }, now: { WriteFixture.now })
        #expect(throws: WriteRejection.unavailable) {
            try verifier.verify(try fixture.item(), context: fixture.context) { _, _, _ in false }
        }
    }

    @Test func aConfirmedCreateDoesNotExcuseADeleteOfTheSameType() throws {
        let ledger = WriteLedger(url: nil)
        try ledger.markConfirmed(credential: WriteFixture.credential, type: "HKQuantityTypeIdentifierBodyMass", operation: "create")
        var spec = WriteFixture.Spec()
        spec.op = "delete"
        let write = try fixture.verifier.verify(try fixture.item(spec), context: fixture.context) {
            ledger.hasConfirmed(credential: $0, type: $1, operation: $2)
        }
        #expect(write.needsConfirmation)
    }
}
