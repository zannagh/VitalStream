import SwiftUI
import VitalStreamKit

/// The new recovery kit and the confirmation: the owner writes the code down and types two of its groups back; only then
/// does the phone sign and send the move. The first manifest of the phone asks for the date as well.
struct PhoneMoveView: View {
    let prepared: PhoneMovePrepared
    let flow: PhoneMoveFlow

    @Environment(\.dismiss) private var dismiss
    @Environment(\.isSceneCaptured) private var isCaptured
    @State private var typed: [Int: String] = [:]
    @State private var question: TimeQuestion?
    @State private var failure: String?
    @State private var isWorking = false
    @State private var isDone = false

    var body: some View {
        NavigationStack {
            Form {
                if isDone {
                    Section {
                        Text("This iPhone now holds the account's keys. The server keeps only locked data.")
                        Button("Close") { dismiss() }
                    }
                } else {
                    kit
                    confirmation
                }
            }
            .privacyCover()
            .navigationTitle("Move the keys")
            .alert(
                question.map { "Is it \(Self.date($0))?" } ?? "",
                isPresented: Binding(get: { question != nil }, set: { if !$0 { question = nil } })
            ) {
                Button("Yes") { answer() }
                Button("No", role: .cancel) { failure = "Set this iPhone's date and time, then try again." }
            } message: {
                Text("The move is signed with this date.")
            }
        }
    }

    @ViewBuilder
    private var kit: some View {
        Section {
            Text("Test accounts only. If this iPhone's Secure Enclave key is lost (the iPhone is reset or replaced), the account's data is lost: the way to recover it is not built yet. After the move this app stops syncing until sync works with keys on the phone.")
                .foregroundStyle(.orange)
        }
        Section {
            // Never selectable, and hidden while the screen is recorded or mirrored; `privacyCover` hides it in the
            // app switcher.
            if isCaptured {
                Text("Hidden while the screen is recorded or shared.")
            } else {
                Text(prepared.recoveryCode).font(.title3.monospaced())
            }
            Text("Write it down and keep it away from this iPhone.")
        } header: {
            Text("Your new recovery code")
        }
        Section("This account's new identity words") {
            Text(prepared.identityWords.joined(separator: " ")).font(.body.monospaced())
        }
        Section {
            Text("Key epoch \(prepared.kitKeyEpoch) · counter \(prepared.kitCounter)").font(.body.monospaced())
            Text("Write both numbers down with the code: a recovery needs them, so the server cannot serve older keys.")
        } header: {
            Text("For the recovery kit")
        }
    }

    @ViewBuilder
    private var confirmation: some View {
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
        Section {
            Button("Move the keys to this phone") { Task { await finish(nil) } }
                .disabled(isWorking || typed.values.filter { !$0.isEmpty }.count < prepared.groupsToTypeBack.count)
            Button("Not now", role: .cancel) { dismiss() }
        }
    }

    private func binding(_ number: Int) -> Binding<String> {
        Binding(get: { typed[number] ?? "" }, set: { typed[number] = $0 })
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
                prepared, typed: typed, slotFolder: try Self.folder(),
                protectedDataAvailable: UIApplication.shared.isProtectedDataAvailable, timeConfirmation: confirmation)
            isDone = true
        } catch PhoneManifestSigningError.askOwner(let asked) {
            question = asked
        } catch PhoneMoveFolderError.unavailable {
            failure = "This iPhone has no place for the keys. Nothing was moved."
        } catch PhoneMoveRefusal.recoveryNotConfirmed {
            failure = "These groups do not match the code. Check what you wrote down."
        } catch {
            failure = "The move did not finish. Try again; nothing is moved twice."
        }
    }

    private static func date(_ question: TimeQuestion) -> String {
        Date(timeIntervalSince1970: Double(question.datedAtMs) / 1000).formatted(date: .complete, time: .shortened)
    }

    /// The account's slot, RK and its Secure Enclave key, outside backups. No fallback: a folder the system may empty
    /// would lose the keys.
    static func folder() throws -> URL {
        guard let base = try? FileManager.default.url(
            for: .applicationSupportDirectory, in: .userDomainMask, appropriateFor: nil, create: true)
        else {
            throw PhoneMoveFolderError.unavailable
        }
        return base.appendingPathComponent("PhoneKeys", isDirectory: true)
    }
}
