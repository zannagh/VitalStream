import SwiftUI
import VitalStreamKit

/// The chosen server: the default one, preselected, or the person's own, which is kept only once a VitalStream server
/// answers at the typed address.
struct ServerChoiceSection: View {
    let choice: ServerChoice

    @State private var isTyping = false
    @State private var address = ""
    @State private var isChecking = false
    @State private var problem: String?

    var body: some View {
        Section {
            ServerIdentityView(host: choice.server.host, fullURL: choice.server.url.absoluteString)
            if isTyping {
                addressField
            } else {
                Button("Use my own server", systemImage: "server.rack") { isTyping = true }
                if !choice.isDefault {
                    Button("Use \(choice.defaultServer.host)", systemImage: "arrow.uturn.backward") { choice.useDefault() }
                }
            }
        } header: {
            Text("Server")
        } footer: {
            Text("Where your account is, or will be. A scanned code names its own server; the app says when that is "
                + "not this one.")
        }
    }

    @ViewBuilder
    private var addressField: some View {
        TextField("health.example.org:8443", text: $address)
            .keyboardType(.URL)
            .textContentType(.URL)
            .textInputAutocapitalization(.never)
            .autocorrectionDisabled()
            .onSubmit(save)
        if let problem {
            Label(problem, systemImage: "exclamationmark.triangle.fill")
                .foregroundStyle(.red)
                .accessibilityLabel("Problem: \(problem)")
        }
        Button(isChecking ? "Checking…" : "Save", action: save)
            .disabled(address.isEmpty || isChecking)
        Button("Cancel", role: .cancel) {
            isTyping = false
            problem = nil
        }
    }

    private func save() {
        let typed = address
        isChecking = true
        Task {
            problem = await choice.use(typed)
            isChecking = false
            if problem == nil {
                isTyping = false
                address = ""
            }
        }
    }
}
