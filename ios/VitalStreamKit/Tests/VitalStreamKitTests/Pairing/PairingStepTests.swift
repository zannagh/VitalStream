import Testing
@testable import VitalStreamKit

/// What each enrollment failure tells the person.
struct PairingStepTests {
    @Test func eachEnrollmentFailureSaysWhatToDo() {
        let cases: [(EnrollmentError, Bool, Bool)] = [
            (.codeRefused, true, false), (.tooManyDevices, true, false), (.storage, false, false),
            (.rateLimited, false, false), (.answerNotStored, false, true), (.unreachable, false, true),
        ]
        for (error, startOver, mayBeEnrolled) in cases {
            let outcome = PairingTexts.enrollment(error)
            #expect(outcome.startOver == startOver, "\(error)")
            #expect(outcome.mayBeEnrolled == mayBeEnrolled, "\(error)")
            #expect(!outcome.text.isEmpty)
        }
    }

    @Test func aRefusedRecoveryCodeOrASecondRecoveryDeviceSaysWhereOnTheWebToGo() {
        #expect(PairingTexts.recoveryEnrollment(.codeRefused).text.contains("Recover on a new iPhone"))
        #expect(PairingTexts.recoveryEnrollment(.tooManyDevices).text.contains("Freeze the phone keys"))
        #expect(PairingTexts.recoveryEnrollment(.unreachable).text == PairingTexts.enrollment(.unreachable).text)
    }
}
