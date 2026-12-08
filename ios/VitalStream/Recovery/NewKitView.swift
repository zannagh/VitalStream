import LocalAuthentication
import SwiftUI
import VitalStreamKit

/// A lost recovery kit: after Face ID the phone makes new keys and a new kit; the owner writes the code, words and both
/// numbers down and types two groups back, and only then is the change sent. The old kit opens nothing afterwards.
struct NewKitView: View {
    let renewal: PhoneKitRenewal

    @Environment(\.dismiss) private var dismiss
    @State private var prepared: PhoneKitRenewalPrepared?
    @State private var typed: [Int: String] = [:]
    @State private var question: TimeQuestion?
    @State private var failure: String?
    @State private var isWorking = false
    @State private var isDone = false
    @State private var mayCancelRecovery = false

    var body: some View {
        NavigationStack {
            Form {
                if isDone {
                    Section {
                        Text("Done. Only the new kit opens the keys now; destroy the old one if you find it.")
                        Button("Close") { dismiss() }
                    }
                } else if let prepared {
                    RecoveryKitSection(
                        code: prepared.recoveryCode, words: prepared.identityWords, keyEpoch: prepared.kitKeyEpoch,
                        counter: prepared.kitCounter)
                    confirmation(prepared)
                } else {
                    Section {
                        Text("This iPhone makes new keys and a new recovery kit. The lost kit then opens nothing, and the server and the web page are told.")
                        Button("Open the keys with Face ID") { Task { await prepare() } }
                            .disabled(isWorking)
                    }
                }
                if let failure {
                    Section { Text(failure).foregroundStyle(.red) }
                }
                if mayCancelRecovery {
                    Section {
                        Button("Cancel a waiting recovery", role: .destructive) { Task { await cancelRecovery() } }
                            .disabled(isWorking)
                    } footer: {
                        Text("If someone started a recovery of this account, it goes before a new kit. Cancelling it here also stops new recoveries for a week.")
                    }
                }
            }
            .privacyCover()
            .navigationTitle("New recovery kit")
            .alert(
                question.map { "Is it \(Self.date($0))?" } ?? "",
                isPresented: Binding(get: { question != nil }, set: { if !$0 { question = nil } })
            ) {
                Button("Yes") { answer() }
                Button("No", role: .cancel) { failure = "Set this iPhone's date and time, then try again." }
            } message: {
                Text("The new keys are signed with this date.")
            }
        }
    }

    @ViewBuilder
    private func confirmation(_ prepared: PhoneKitRenewalPrepared) -> some View {
        Section("Type back from what you wrote down") {
            ForEach(prepared.groupsToTypeBack, id: \.self) { number in
                TextField("Group \(number) of 8", text: binding(number))
                    .textInputAutocapitalization(.characters)
                    .autocorrectionDisabled()
                    .font(.body.monospaced())
            }
        }
        Section {
            Button("Make the new kit") { Task { await finish(nil) } }
                .disabled(isWorking || typed.values.filter { !$0.isEmpty }.count < prepared.groupsToTypeBack.count)
            Button("Not now", role: .cancel) { dismiss() }
        }
    }

    private func binding(_ number: Int) -> Binding<String> {
        Binding(get: { typed[number] ?? "" }, set: { typed[number] = $0 })
    }

    private func prepare() async {
        failure = nil
        isWorking = true
        defer { isWorking = false }
        let owner = LAContext()
        defer { owner.invalidate() }
        guard (try? await owner.evaluatePolicy(.deviceOwnerAuthentication, localizedReason: "Make a new recovery kit")) == true
        else { return }
        do {
            prepared = try await renewal.prepare(
                slotFolder: try PhoneMoveView.folder(), protectedDataAvailable: UIApplication.shared.isProtectedDataAvailable,
                owner: owner)
        } catch {
            failure = "The keys could not be opened. Try again; nothing was changed."
        }
    }

    private func cancelRecovery() async {
        isWorking = true
        defer { isWorking = false }
        do {
            let cancelled = try await renewal.cancelWaitingRecovery()
            mayCancelRecovery = false
            failure = cancelled
                ? "The waiting recovery was cancelled. Make the new kit again."
                : "No recovery waits. The phone keys may be frozen: the web page says until when."
        } catch {
            failure = "The recovery could not be cancelled. Try again."
        }
    }

    private func answer() {
        guard let asked = question else { return }
        let yes = asked.answered(atMs: Int64(Date().timeIntervalSince1970 * 1000))
        question = nil
        Task { await finish(yes) }
    }

    private func finish(_ confirmation: OwnerTimeConfirmation?) async {
        guard let prepared else { return }
        failure = nil
        isWorking = true
        defer { isWorking = false }
        do {
            try await renewal.finish(
                prepared, typed: typed, slotFolder: try PhoneMoveView.folder(),
                protectedDataAvailable: UIApplication.shared.isProtectedDataAvailable, timeConfirmation: confirmation)
            isDone = true
        } catch PhoneManifestSigningError.askOwner(let asked) {
            question = asked
        } catch PhoneRecoveryRefusal.newCodeNotConfirmed {
            failure = "These groups do not match the new code. Check what you wrote down."
        } catch PhoneRecoveryRefusal.refused {
            self.prepared = nil
            mayCancelRecovery = true
            failure = "The server refused the new keys: a recovery of this account waits (cancel it first), or the phone keys are frozen. Nothing changed; the old kit still works."
        } catch {
            failure = "The new kit was not sent. Try again; it is not sent twice."
        }
    }

    private static func date(_ question: TimeQuestion) -> String {
        Date(timeIntervalSince1970: Double(question.datedAtMs) / 1000).formatted(date: .complete, time: .shortened)
    }
}
