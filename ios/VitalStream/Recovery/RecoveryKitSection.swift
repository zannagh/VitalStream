import SwiftUI

/// A recovery kit to write down: the code (never selectable, hidden while the screen is recorded or shared; the screen's
/// `privacyCover` hides it in the app switcher), the identity key's eight words, and the key epoch and counter a recovery
/// needs so the server cannot serve older keys.
struct RecoveryKitSection: View {
    let code: String
    let words: [String]
    let keyEpoch: Int64
    let counter: Int64

    @Environment(\.isSceneCaptured) private var isCaptured

    var body: some View {
        Section {
            if isCaptured {
                Text("Hidden while the screen is recorded or shared.")
            } else {
                Text(code).font(.title3.monospaced())
            }
            Text("Write it down and keep it away from this iPhone.")
        } header: {
            Text("Your new recovery code")
        }
        Section("This account's new identity words") {
            Text(words.joined(separator: " ")).font(.body.monospaced())
        }
        Section {
            Text("Key epoch \(keyEpoch) · counter \(counter)").font(.body.monospaced())
            Text("Write both numbers down with the code: a recovery needs them, so the server cannot serve older keys.")
        } header: {
            Text("For the recovery kit")
        }
    }
}
