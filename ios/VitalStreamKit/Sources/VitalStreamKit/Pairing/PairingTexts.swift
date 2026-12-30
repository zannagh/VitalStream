/// What the pairing screens say when something did not work.
enum PairingTexts {
    /// Whenever an enrollment may have reached the server without the phone learning how it ended.
    static let unknownPhone = "The server may already have added this iPhone. If you do not finish pairing "
        + "with this code, open Phones on the server's web page and unpair the phone you do not recognise."
    static let unreadable = "The pairing could not be read. Unlock the iPhone and try again."
    static let pairingCodeRetired = "This kind of code is no longer used. Set up a new account's iPhone with the code on "
        + "the server's setup page; for a new iPhone of an existing account, use Security, Recover on a new iPhone."
    static let notACode = "This is not a VitalStream setup or recovery code."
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
    static let recoveryDone = "This iPhone holds your account's keys now, and the old iPhone was unpaired. "
        + "Allow access to Health to start syncing."
    static let recoveryServerUnreachable = "The server could not be asked where the recovery stands. Nothing changed on "
        + "this iPhone."
    static let recoveryStoreUnavailable = "This iPhone's key store cannot be used now, so the recovery could not be "
        + "finished. Unlock this iPhone and try again."
    static let recoveryNotConfirmed = "This iPhone holds the account's keys, but the server did not confirm them as the "
        + "account's newest. Try again in a moment."
    static let recoveryOtherAccount = "The server answered for another account than the one this iPhone recovers. Nothing "
        + "changed on this iPhone."
    static let recoveryBusy = "The recovery is still talking to the server. Try again when it is done."
    static let recoveryStoreLocked = "This iPhone's key store cannot be used now. Unlock this iPhone and try again."
    static let setAsideReason = "Set this recovery aside. Its keys stay on this iPhone."
    static let deleteSetAsideReason = "Delete the keys of the recovery you set aside."
    static let notSetAside = "The recovery could not be set aside. Nothing changed. Check that this iPhone has free storage, "
        + "then try again."
    static let setAsideKeyLost = "The recovery was left. Its files are kept on this iPhone, but the key that opens them is "
        + "gone, so it cannot be continued here."
    static let notContinued = "The recovery could not be continued. It is still set aside, with its keys."
    static let enrolmentOpen = "A code you scanned is not finished on this iPhone. Finish it, or scan it again and go back, "
        + "before you continue this recovery."
    static let setAsideNotDeleted = "The keys could not be deleted. Try again."
    static let recoveryDeviceUnknown = "The server no longer knows this iPhone as the recovery device. It was removed on "
        + "the web, or its week is over."
    static let setupAbandoned = "The setup was removed from this iPhone. The server still lists it until the setup page "
        + "shows a new code at least an hour after this iPhone connected to it."
    static let setupNotStored = "The finished setup could not be noted on this iPhone. Unlock it and try again."

    static func recoveryMayHoldKeys(_ host: String) -> String {
        "This iPhone may hold the only keys to your data on \(host), so it keeps them and the recovery."
    }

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
            (true, false, "The code was not accepted. It works once, for a short time. Get a new one.")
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
