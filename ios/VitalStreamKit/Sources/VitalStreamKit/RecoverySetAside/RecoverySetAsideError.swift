/// Why a recovery was not set aside or not continued. Nothing changed then.
enum RecoverySetAsideError: Error, Equatable {
    /// The credentials changed while they were copied.
    case credentialsChanged
    /// This iPhone is paired, or a code's enrolment is still open.
    case notFree
}
