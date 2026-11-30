/// Why the server did not enroll the phone.
public enum EnrollmentError: Error, Equatable, Sendable {
    /// 403: the code is used, expired or unknown. A new one is needed.
    case codeRefused
    /// 409: the account has the most phones it may have.
    case tooManyDevices
    /// No usable answer; trying again with the same code is safe.
    case unreachable
    case rateLimited
    /// The phone could not keep its key or secret.
    case storage
    /// The server enrolled the phone, but the phone could not keep the answer.
    case answerNotStored
}
