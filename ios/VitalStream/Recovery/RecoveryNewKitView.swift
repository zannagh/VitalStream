import SwiftUI
import VitalStreamKit

/// The new recovery kit and its confirmation, then the request: the owner writes the new code and numbers down and types
/// two groups back; only then does this iPhone sign the change and send it with a proof of the old code (never the code).
/// Its first manifest asks for the date as well.
struct RecoveryNewKitView: View {
    let prepared: PhoneRecoveryPrepared
    let onSent: () -> Void

    @Environment(PairingStore.self) private var pairing
    @State private var typed: [Int: String] = [:]
    @State private var question: TimeQuestion?
    @State private var failure: String?
    @State private var isWorking = false

    var body: some View {
        RecoveryKitSection(
            code: prepared.recoveryCode, words: prepared.identityWords, keyEpoch: prepared.kitKeyEpoch,
            counter: prepared.kitCounter)
        Section("Type back from what you wrote down") {
            ForEach(prepared.groupsToTypeBack, id: \.self) { number in
                TextField("Group \(number) of 8", text: binding(number))
                    .textInputAutocapitalization(.characters)
                    .autocorrectionDisabled()
                    .font(.body.monospaced())
            }
        }
        if let failure {
            Section { Text(failure).foregroundStyle(.red) }
        }
        if pairing.mayHaveSent {
            UnansweredSendSection(subject: "recovery", newKitCounts: "after the 24 hours")
        }
        Section {
            Button(pairing.mayHaveSent ? "Send it again" : "Start the recovery") { Task { await send(nil) } }
                .disabled(isWorking || typed.values.filter { !$0.isEmpty }.count < prepared.groupsToTypeBack.count)
        } footer: {
            Text("The server carries it out after 24 hours. Your old iPhone and the web page are told and can cancel it.")
        }
        .alert(
            question.map { "Is it \(Self.date($0))?" } ?? "",
            isPresented: Binding(get: { question != nil }, set: { if !$0 { question = nil } })
        ) {
            Button("Yes") { answer() }
            Button("No", role: .cancel) { failure = "Set this iPhone's date and time, then try again." }
        } message: {
            Text("The recovery is signed with this date.")
        }
    }

    private func binding(_ number: Int) -> Binding<String> {
        Binding(get: { typed[number] ?? "" }, set: { typed[number] = $0 })
    }

    private func answer() {
        guard let asked = question else { return }
        let yes = asked.answered(atMs: Int64(Date().timeIntervalSince1970 * 1000))
        question = nil
        Task { await send(yes) }
    }

    private func send(_ confirmation: OwnerTimeConfirmation?) async {
        failure = nil
        isWorking = true
        defer { isWorking = false }
        do {
            _ = try await pairing.requestRecovery(
                prepared, typed: typed, slotFolder: try PhoneKeysFolder.url(),
                protectedDataAvailable: UIApplication.shared.isProtectedDataAvailable, timeConfirmation: confirmation)
            onSent()
        } catch PhoneManifestSigningError.askOwner(let asked) {
            question = asked
        } catch PhoneRecoveryRefusal.newCodeNotConfirmed {
            failure = "These groups do not match the new code. Check what you wrote down."
        } catch PhoneRecoveryRefusal.refused {
            failure = "The server refused the recovery: a recovery may already wait, it was cancelled on your old iPhone in the last seven days, an unpairing of the old iPhone asked on the web waits, or the keys changed. Nothing was carried out."
        } catch PhoneSendFailure.mayHaveArrived {
            // The page says so for as long as that is open.
        } catch {
            failure = "The recovery was not sent. Try again."
        }
    }

    private static func date(_ question: TimeQuestion) -> String {
        Date(timeIntervalSince1970: Double(question.datedAtMs) / 1000).formatted(date: .complete, time: .shortened)
    }
}
