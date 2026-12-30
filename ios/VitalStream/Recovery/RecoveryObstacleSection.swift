import SwiftUI
import VitalStreamKit

/// What the server did instead of saying where the recovery stands, with "Try again".
struct RecoveryObstacleSection: View {
    let obstacle: RecoveryObstacle
    let host: String
    let lastAnswer: Date?
    let isWorking: Bool
    let onTryAgain: () -> Void

    var body: some View {
        Section {
            Text(text)
            Button("Try again", systemImage: "arrow.clockwise", action: onTryAgain)
                .disabled(isWorking)
        } footer: {
            if let footer {
                Text(footer)
            }
        }
    }

    private var text: String {
        switch obstacle {
        case .offline: "This iPhone is offline. The recovery goes on when it has a connection again."
        case .noAnswer: "\(host) does not answer. Nothing changed on this iPhone."
        case .serverError: "\(host) answers, but with an error. Nothing changed on this iPhone."
        case .unknownDevice:
            "\(host) answers, but says it does not know this iPhone. The recovery may have been cancelled on your old iPhone "
                + "or on the web page."
        case .thisPhone: "Something failed on this iPhone. Check that it has free storage, then try again. No keys were deleted."
        }
    }

    private var footer: String? {
        switch obstacle {
        case .offline:
            return "The 24 hours run on the server, also while this iPhone is offline."
        case .thisPhone:
            return nil
        case .noAnswer, .serverError:
            return lastAnswer.map { "Last answer: \(Self.text($0))" }
        case .unknownDevice(let accessMayHaveEnded):
            let stranger = "If you did not expect this, the address may belong to someone else now."
            return accessMayHaveEnded ? stranger + " " + Self.ended : stranger
        }
    }

    private static let ended = "This iPhone may ask the server for 7 days, or for 30 once it took over the keys. After that, "
        + "recover the account again; if the recovery was carried out, that needs the new recovery kit."

    // "yesterday, 21:14"
    private static func text(_ date: Date) -> String {
        let formatter = DateFormatter()
        formatter.dateStyle = .medium
        formatter.timeStyle = .short
        formatter.doesRelativeDateFormatting = true
        return formatter.string(from: date)
    }
}
