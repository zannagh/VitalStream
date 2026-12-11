import SwiftUI
import VitalStreamKit

/// "New here? Create an account": asks the chosen server how accounts are made there. Accounts are made on its web page
/// in Safari, because passkeys are made on the web; the app then scans the setup code that page shows.
struct CreateAccountSection: View {
    let choice: ServerChoice

    @Environment(\.openURL) private var openURL
    @State private var advice: SignUpAdvice?
    @State private var isAsking = false

    var body: some View {
        Section {
            Button(isAsking ? "Asking the server…" : "Create an account", systemImage: "person.crop.circle.badge.plus") {
                ask()
            }
            .disabled(isAsking)
            if let advice {
                answer(advice)
            }
        } header: {
            Text("New here?")
        }
        .onChange(of: choice.server) { advice = nil }
    }

    @ViewBuilder
    private func answer(_ advice: SignUpAdvice) -> some View {
        switch advice {
        case .noServer:
            Text(ServerChoice.noServer).foregroundStyle(.red)
        case .updateNeeded(let minApp):
            Text("This server needs VitalStream \(minApp) or later. Update the app from the App Store first.")
                .foregroundStyle(.red)
        case .inviteOnly(let page):
            Text(SignUpAdvice.inviteOnlyText)
            Link("VitalStream on GitHub", destination: SignUpAdvice.source)
            Button("I have an invite code", systemImage: "safari") { openURL(page) }
            Text(Self.comeBack).foregroundStyle(.secondary)
        case .open:
            Text(Self.comeBack).foregroundStyle(.secondary)
        }
    }

    private static let comeBack = "Create the account on the server's web page in Safari, then come back and scan the code."

    private func ask() {
        isAsking = true
        Task {
            let answer = await choice.signUpAdvice(appVersion: AppInfo.version)
            advice = answer
            isAsking = false
            if case .open(let page) = answer {
                openURL(page)
            }
        }
    }
}
