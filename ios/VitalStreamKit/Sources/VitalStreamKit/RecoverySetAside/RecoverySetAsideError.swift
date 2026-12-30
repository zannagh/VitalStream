/// Why a recovery was not set aside or not continued. Nothing changed then.
enum RecoverySetAsideError: Error, Equatable {
    /// The credentials changed while they were copied.
    case credentialsChanged
    /// This iPhone is paired, or a code's enrolment is still open.
    case notFree
    /// This iPhone holds other keys of the account in use: the owner is asked first.
    case otherKeys
    /// The entry holds keys without a pairing, so there is no recovery to continue.
    case keysOnly
}
