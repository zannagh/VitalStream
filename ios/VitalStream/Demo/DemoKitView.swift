import SwiftUI
import VitalStreamKit

/// What a recovery kit looks like, with a made-up code that recovers nothing.
struct DemoKitView: View {
    var body: some View {
        Form {
            Section {
                Label("Demo: this kit is made up and recovers nothing.", systemImage: "theatermasks.fill")
                    .foregroundStyle(.orange)
            } footer: {
                Text("A real account's iPhone shows its kit once, when it makes the account's keys.")
            }
            RecoveryKitSection(code: DemoData.recoveryCode, words: DemoData.identityWords, keyEpoch: 0, counter: 0)
        }
        .privacyCover()
        .navigationTitle("Recovery kit")
    }
}
