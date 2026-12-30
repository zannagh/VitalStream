import SwiftUI

/// After a send without an answer: the server may have taken the new keys, so no kit may be thrown away.
struct UnansweredSendSection: View {
    /// What was sent: "recovery" or "move".
    let subject: String
    /// From when on only the new kit opens the keys, if it arrived.
    let newKitCounts: String

    var body: some View {
        Section {
            WarningRow(text: "No answer came. The \(subject) may have reached the server.")
            Text("Keep both recovery kits, the old one and the new one. If it arrived, only the new one opens the keys \(newKitCounts).")
            Text("You can send it again; nothing is sent twice.")
        }
    }
}
