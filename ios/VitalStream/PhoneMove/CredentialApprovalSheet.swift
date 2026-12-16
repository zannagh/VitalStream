import LocalAuthentication
import SwiftUI
import VitalStreamKit

/// Approving one key: the owner types back all eight words the client tool prints for its key, sees what it will read
/// and until when, and approves with Face ID. Reading more, or longer, than this iPhone granted before needs the separate
/// "Add" screen. A key this iPhone approved can be stopped here.
struct CredentialApprovalSheet: View {
    let entry: CredentialForPhone
    let flow: CredentialReapproval
    let done: () -> Void

    @Environment(\.dismiss) private var dismiss
    @State private var check: CredentialWordsCheck?
    @State private var proposal: CredentialGrantProposal?
    @State private var choice: CredentialGrantChoice?
    @State private var typed = ""
    @State private var question: TimeQuestion?
    @State private var failure: String?
    @State private var isWorking = false

    var body: some View {
        NavigationStack {
            Form {
                if let maker = CredentialApprovalRow.maker(entry) {
                    Section { Text(maker) }
                }
                if proposal?.stopNotApplied == true {
                    Section {
                        Text("Your last stop of this key was not applied: the server refused it, so the key still reads your data. Stop it again below.")
                            .foregroundStyle(.orange)
                    }
                }
                wordsSection
                if let proposal, let choice {
                    CredentialChoiceSection(proposal: proposal, choice: choice, isWriter: entry.isWriter) { self.choice = $0 }
                }
                if let failure {
                    Section { Text(failure).foregroundStyle(.red) }
                }
                Section {
                    Button("Approve with Face ID") { Task { await run(stop: false, nil) } }
                        .disabled(isWorking || check == nil || choice == nil || Self.wordCount(typed) < 8)
                    if proposal?.canStop == true {
                        Button("Stop this key", role: .destructive) { Task { await run(stop: true, nil) } }.disabled(isWorking)
                    }
                    Button("Not now", role: .cancel) { dismiss() }
                }
            }
            .navigationTitle(entry.name)
            .task { await load() }
            .alert(
                question.map { "Is it \(Date(timeIntervalSince1970: Double($0.datedAtMs) / 1000).formatted(date: .complete, time: .shortened))?" } ?? "",
                isPresented: Binding(get: { question != nil }, set: { if !$0 { question = nil } })
            ) {
                Button("Yes") { answer() }
                Button("No", role: .cancel) { failure = "Set this iPhone's date and time, then try again." }
            }
        }
    }

    @ViewBuilder
    private var wordsSection: some View {
        Section {
            if check != nil {
                TextField("All eight words, in order", text: $typed, axis: .vertical)
                    .textInputAutocapitalization(.never)
                    .autocorrectionDisabled()
            } else {
                Text("This key's words cannot be shown, so it cannot be approved.")
            }
        } header: {
            Text("Words from the client tool")
        } footer: {
            Text("The client tool prints eight words for its key. Type all eight. If they do not match, nothing is approved: the server may have put in a key that is not yours.")
        }
    }

    // Runs again when the "Add" screen closes: what is chosen and typed stays.
    private func load() async {
        guard proposal == nil else { return }
        check = try? CredentialWordsCheck(for: entry)
        do {
            let found = try await flow.proposal(
                for: entry, slotFolder: try PhoneMoveView.folder(), protectedDataAvailable: UIApplication.shared.isProtectedDataAvailable)
            (proposal, choice) = (found, found.choice)
        } catch CredentialReapprovalError.unreadableExpiry {
            failure = "The server gave no readable expiry for this key, so it cannot be approved."
        } catch CredentialReapprovalError.lifetime {
            failure = "This key has expired, or nearly, so it cannot be approved."
        } catch CredentialReapprovalError.serverDisagrees {
            failure = "The server's record of this key's approval is not the one this iPhone signed. Nothing is approved."
        } catch {
            failure = "This iPhone cannot approve this key: it reads no group this iPhone's keys list."
        }
    }

    private func answer() {
        guard let asked = question else { return }
        question = nil
        Task { await run(stop: false, asked.answered(atMs: Int64(Date().timeIntervalSince1970 * 1000))) }
    }

    private func run(stop: Bool, _ confirmation: OwnerTimeConfirmation?) async {
        failure = nil
        isWorking = true
        defer { isWorking = false }
        let words: ConfirmedWords?
        do {
            words = stop ? nil : try check?.confirm(typed)
        } catch {
            failure = "These words are not this key's. Do not approve it; check the client tool."
            return
        }
        let owner = LAContext()
        defer { owner.invalidate() }
        let reason = stop ? "Stop \(entry.name)" : "Approve \(entry.name) to \(entry.isWriter ? "write" : "read") your data"
        guard (try? await owner.evaluatePolicy(.deviceOwnerAuthentication, localizedReason: reason)) == true else { return }
        do {
            let folder = try PhoneMoveView.folder()
            let available = UIApplication.shared.isProtectedDataAvailable
            if stop {
                try await flow.stop(entry, slotFolder: folder, protectedDataAvailable: available, owner: owner, timeConfirmation: confirmation)
            } else if let words, let choice {
                try await flow.approve(
                    entry, words: words, choice: choice, slotFolder: folder, protectedDataAvailable: available, owner: owner,
                    timeConfirmation: confirmation)
            }
            done()
            dismiss()
        } catch PhoneManifestSigningError.askOwner(let asked) {
            question = asked
        } catch CredentialReapprovalError.refusedByServer(let status) {
            failure = "The server refused this approval (\(status)). It is not sent again; you can stop the key here."
            proposal = nil
            await load()
        } catch {
            failure = "It did not go through. Try again; nothing is granted twice."
        }
    }

    static func wordCount(_ text: String) -> Int {
        text.split { $0.isWhitespace || $0 == "," }.count
    }
}
