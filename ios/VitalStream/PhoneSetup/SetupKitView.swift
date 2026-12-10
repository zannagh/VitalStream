import SwiftUI
import VitalStreamKit

/// The new account's recovery kit and the confirmation: the owner writes the code down and types two of its groups back;
/// only then does the phone sign and send the account's first manifest. The first manifest asks for the date as well.
struct SetupKitView: View {
    let prepared: PhoneSetupPrepared
    let flow: PhoneSetupFlow
    let onDone: () -> Void

    @State private var typed: [Int: String] = [:]
    @State private var question: TimeQuestion?
    @State private var failure: String?
    @State private var isWorking = false

    var body: some View {
        Form {
            Section {
                Text("Write the recovery kit below down (the code, the words and both numbers). If this iPhone is lost, reset or replaced, another iPhone recovers the keys with it after a 24-hour wait. The account's data is lost only if both this iPhone and the kit are gone. This kit counts only once the setup is finished below.")
                    .foregroundStyle(.orange)
            }
            RecoveryKitSection(
                code: prepared.recoveryCode, words: prepared.identityWords, keyEpoch: prepared.kitKeyEpoch,
                counter: prepared.kitCounter)
            RecoveryTypeBackSection(groups: prepared.groupsToTypeBack, typed: $typed)
            if let failure {
                Section { Text(failure).foregroundStyle(.red) }
            }
            Section {
                Button("Finish setup") { Task { await finish(nil) } }
                    .disabled(isWorking || !RecoveryTypeBackSection.isFilled(typed, groups: prepared.groupsToTypeBack))
            }
        }
        .privacyCover()
        .navigationTitle("Recovery kit")
        .alert(
            question.map { "Is it \(Self.date($0))?" } ?? "",
            isPresented: Binding(get: { question != nil }, set: { if !$0 { question = nil } })
        ) {
            Button("Yes") { answer() }
            Button("No", role: .cancel) { failure = "Set this iPhone's date and time, then try again." }
        } message: {
            Text("The account's first key list is signed with this date.")
        }
    }

    private func answer() {
        guard let asked = question else { return }
        let yes = asked.answered(atMs: Int64(Date().timeIntervalSince1970 * 1000))
        question = nil
        Task { await finish(yes) }
    }

    private func finish(_ confirmation: OwnerTimeConfirmation?) async {
        failure = nil
        isWorking = true
        defer { isWorking = false }
        do {
            try await flow.finish(
                prepared, typed: typed, slotFolder: try PhoneMoveView.folder(),
                protectedDataAvailable: UIApplication.shared.isProtectedDataAvailable, timeConfirmation: confirmation)
            onDone()
        } catch PhoneManifestSigningError.askOwner(let asked) {
            question = asked
        } catch PhoneMoveFolderError.unavailable {
            failure = "This iPhone has no place for the keys. Nothing was sent."
        } catch PhoneMoveRefusal.recoveryNotConfirmed {
            failure = "These groups do not match the code. Check what you wrote down."
        } catch {
            failure = "The setup did not finish. Try again; nothing is sent twice."
        }
    }

    private static func date(_ question: TimeQuestion) -> String {
        Date(timeIntervalSince1970: Double(question.datedAtMs) / 1000).formatted(date: .complete, time: .shortened)
    }
}
