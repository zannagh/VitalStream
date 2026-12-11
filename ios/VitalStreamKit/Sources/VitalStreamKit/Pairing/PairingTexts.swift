/// What the pairing screens say when something did not work.
enum PairingTexts {
    /// Whenever an enrollment may have reached the server without the phone learning how it ended.
    static let unknownPhone = "The server may already have added this iPhone. If you do not finish pairing "
        + "with this code, open Phones on the server's web page and unpair the phone you do not recognise."
    static let unreadable = "The pairing could not be read. Unlock the iPhone and try again."
    static let codeExpired = "This pairing code has expired. Show a new one on the server's web page."
    static let serverNotHTTPS = "This code names a server the app does not connect to. The server must use HTTPS."
    static let notACode = "This is not a VitalStream pairing code."
    static let addressFormat = "Enter the server's address without a path: health.example.org, health.example.org:8443 "
        + "or https://health.example.org:8443. It must use HTTPS."
    static let ownerReason = "Unpair this iPhone to pair it with another server."
    static let unpairRefused = "The server refused to unpair this iPhone (it may be the last one able to cancel a pending "
        + "reset). Check the server's web page and unpair it there, then try again."
    static let oldServerNotTold = "The old server could not be told. Unpair this iPhone on its web page."
    static let notDeleted = "The pairing could not be deleted from this iPhone. Try again."
    static let serverUnpaired = "The server unpaired this iPhone. Pair it again from the start."
    static let serverUnpairedNotDeleted = "The server unpaired this iPhone, but its pairing could not be deleted here. "
        + "Try unpairing again."
    static let setupDone = "Your account is ready: this iPhone holds its keys, and the server keeps only locked data. "
        + "Allow access to Health to start syncing."
    static let setupAbandoned = "The setup was removed from this iPhone. The server still lists it until the setup page "
        + "shows a new code at least an hour after this iPhone connected to it."
    static let setupNotStored = "The finished setup could not be noted on this iPhone. Unlock it and try again."

    /// As `enrollment`, for a setup QR: a refused code needs a new QR from the setup page.
    static func setupEnrollment(_ error: EnrollmentError) -> (startOver: Bool, mayBeEnrolled: Bool, text: String) {
        switch error {
        case .codeRefused:
            (true, false, "The setup code was not accepted. It works once, for 15 minutes. Show a new one on the setup page.")
        case .tooManyDevices:
            (true, false, "This account already has a phone. Show a new code on the setup page.")
        default:
            enrollment(error)
        }
    }

    /// As `enrollment`, for a recovery QR: a refused code needs a new QR from the web page, and the account may have a
    /// recovery device already.
    static func recoveryEnrollment(_ error: EnrollmentError) -> (startOver: Bool, mayBeEnrolled: Bool, text: String) {
        switch error {
        case .codeRefused:
            (true, false, "The recovery code was not accepted. It works once, for 15 minutes. Show a new one on the "
                + "server's web page (Security, Recover on a new iPhone).")
        case .tooManyDevices:
            (true, false, "Another phone is already set up to recover this account. Remove it on the server's web page "
                + "(Security, Freeze the phone keys), or wait a week.")
        default:
            enrollment(error)
        }
    }

    /// What an enrollment failure means for the person: start over with a new code, or try the same one again; and
    /// whether the server may have added the phone anyway.
    static func enrollment(_ error: EnrollmentError) -> (startOver: Bool, mayBeEnrolled: Bool, text: String) {
        switch error {
        case .codeRefused:
            (true, false, "The pairing code was not accepted. It works once, for 10 minutes. Get a new one.")
        case .tooManyDevices:
            (true, false, "The account has the most phones it may have. Unpair one on the server's web page.")
        case .storage:
            (false, false, "The keys could not be stored on this iPhone.")
        case .rateLimited:
            (false, false, "The server asks to wait. Try again in a moment.")
        case .answerNotStored:
            (false, true, "The keys could not be stored on this iPhone.")
        case .unreachable:
            (false, true, "No usable answer from the server. Try again; the same code is used.")
        }
    }
}
