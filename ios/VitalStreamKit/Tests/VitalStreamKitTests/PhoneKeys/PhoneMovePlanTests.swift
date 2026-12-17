import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// What every plan shares: the recovery kit the owner confirms by typing back two random groups of its code, and the
/// refusal of keys that are not the identity key the phone holds.
struct PhoneMovePlanTests {
    @Test func theOwnerTypesBackTwoRandomGroupsOfTheRecoveryCode() throws {
        let plan = try PhoneMovePlan.genesis(userId: UUID(), phoneId: UUID())
        let groups = plan.keys.recoveryCode.formatted().split(separator: "-").map(String.init)
        let (first, second) = (plan.recoveryChallenge[0], plan.recoveryChallenge[1])
        #expect(plan.recoveryChallenge.count == 2 && first < second && second < 8)

        #expect(plan.confirmsRecovery([first: groups[first], second: " \(groups[second].lowercased()) "]))
        #expect(!plan.confirmsRecovery([first: groups[first]]))
        #expect(!plan.confirmsRecovery([first: groups[first], second: groups[first] == groups[second] ? "!!!!" : groups[first]]))
        let other = (0..<8).first { !plan.recoveryChallenge.contains($0) }!
        #expect(!plan.confirmsRecovery([first: groups[first], other: groups[other]]))
        #expect(plan.recovery.verifier.count == 32)
    }

    @Test func aHandoffOfAnotherIdentityKeyMakesNoPlan() throws {
        let pin = PhoneSlotStoreContractTests.pin()
        let other = KeyHandoffKeys(identity: Curve25519.Signing.PrivateKey(), groups: [])
        #expect(throws: VS1Error.unacceptableKey) {
            try PhoneMovePlan.renewing(pin: pin, handoff: other)
        }
    }
}
