import Foundation

/// What the person reads when approving, retrying or stopping a browser fails.
public enum BrowserApprovalFailureText {
    public static func text(for error: any Error) -> String {
        switch error {
        case let refusal as BrowserGrantUploadRefused: refusal.message
        case BrowserReaderOfferError.otherServer: "This browser is signed in to another server."
        case BrowserReaderOfferError.otherAccount: "This browser is signed in to another account."
        case is BrowserReaderOfferError: "This is not a browser’s approval code."
        case BrowserApprovalFlowError.noKeys: "This phone does not hold this account’s keys, so it cannot approve a browser."
        case BrowserRequestMismatch.notFound, BrowserApprovalFlowError.newCode:
            "Start a new approval in the browser and scan its new code."
        case BrowserRequestMismatch.notPending:
            "This request was approved or has ended. Start a new approval in the browser. "
                + "If you only just started it, check this iPhone’s date and time."
        case is BrowserRequestMismatch: "The server’s request does not match this code. Start again in the browser."
        case is BrowserApprovalNotAuthenticated: "This action needs Face ID, Touch ID or your passcode."
        case BrowserApprovalFlowError.ended: "This approval has ended. Start again in the browser."
        case BrowserApprovalFlowError.stopped: "This browser was already stopped."
        case BrowserApprovalFlowError.changedGroups: "The phone’s keys changed. Scan a new code to review the available groups."
        case BrowserApprovalFlowError.unconfirmed, BrowserApprovalFlowError.pending:
            "The approval is waiting for confirmation. Try again."
        default: "The request did not go through. Try again."
        }
    }
}
