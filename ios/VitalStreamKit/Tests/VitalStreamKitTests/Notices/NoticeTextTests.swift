import Testing
@testable import VitalStreamKit

/// The phone shows its own sentence for the passkey and recovery notices, never the general one.
struct NoticeTextTests {
    @Test func passkeyAndRecoveryNoticesHaveTheirOwnSentence() {
        let general = NoticeText.sentence(for: "SomethingNew")
        let kinds = [
            "PasskeyAdded", "PasskeyRemoved", "RecoveryDeviceAdded", "RecoveryRequested", "RecoveryCancelled",
            "RecoveryCancelledOnWeb", "RecoveryDone", "RecoveryStale", "RecoveryCodeChanged", "RecoveryKitRenewed",
            "PhoneKeysFrozen", "ContextDataDeleted", "PhoneUnpairRequested", "PhoneUnpairRefused", "PhoneUnpairDone",
        ]
        for kind in kinds {
            #expect(NoticeText.sentence(for: kind) != general, "\(kind)")
            #expect(NoticeText.security.contains(kind), "\(kind)")
        }
    }
}
