import SwiftUI
import VitalStreamKit

/// The new phone's side of a move from an iPhone that still works: it shows a QR code with its device and new key, and the
/// key's words; once the old iPhone handed its key over, the owner enters the current recovery kit, writes down the new
/// one and types two groups back, and this iPhone takes over.
struct NewPhoneHandoffView: View {
    let takeover: PhoneHandoffTakeover
    /// The owner leaves the recovery from here, after a move that failed or got no answer.
    let onLeave: () -> Void

    @Environment(PairingStore.self) private var pairing
    @Environment(\.dismiss) private var dismiss
    @State private var handedOver = false
    /// The server refused this iPhone: nothing asks again without a tap.
    @State private var isRefused = false
    @State private var code = ""
    @State private var keyEpoch = ""
    @State private var counter = ""
    @State private var prepared: PhoneHandoffPrepared?
    @State private var typed: [Int: String] = [:]
    @State private var question: TimeQuestion?
    @State private var failure: String?
    @State private var isWorking = false
    @State private var isDone = false

    var body: some View {
        NavigationStack {
            Form {
                content
                if let failure {
                    Section { Text(failure).foregroundStyle(.red) }
                }
            }
            .privacyCover()
            .navigationTitle("Move from your old iPhone")
            .task { await waitForHandoff() }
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
    private var content: some View {
        if isDone {
            Section {
                Text("This iPhone holds the account's keys now. The old iPhone was unpaired.")
                Button("Close") { dismiss() }
            }
        } else if let prepared {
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
            if pairing.mayHaveSent {
                UnansweredSendSection(subject: "move", newKitCounts: "from then on")
            }
            Section {
                Button(pairing.mayHaveSent ? "Send it again" : "Take over the keys") { Task { await finish(nil) } }
                    .disabled(isWorking || typed.values.filter { !$0.isEmpty }.count < prepared.groupsToTypeBack.count)
            }
            if pairing.hasFailedSend {
                Section {
                    Button("Leave this recovery…", action: onLeave).disabled(isWorking)
                }
            }
        } else if handedOver {
            kitEntry
        } else {
            Section {
                QRCodeImage(text: takeover.session.offer.text).frame(maxWidth: 280).frame(maxWidth: .infinity)
                Text(takeover.session.offer.words.joined(separator: " ")).font(.body.monospaced())
                if isRefused {
                    Text("The server says it does not know this iPhone. It is not asked again by itself.")
                    Button("Try again", systemImage: "arrow.clockwise") { Task { await waitForHandoff() } }
                }
            } header: {
                Text("Scan this with your old iPhone")
            } footer: {
                Text("On the old iPhone: Settings, Move the keys to a new iPhone. It shows words too: they must be these. Waiting for the old iPhone.")
            }
        }
    }

    private var kitEntry: some View {
        Section {
            SecureField("Current recovery code", text: $code)
                .textInputAutocapitalization(.characters)
                .autocorrectionDisabled()
                .font(.body.monospaced())
            TextField("Key epoch", text: $keyEpoch).keyboardType(.numberPad)
            TextField("Counter", text: $counter).keyboardType(.numberPad)
            Button("Continue") { Task { await prepare() } }
                .disabled(isWorking || code.isEmpty || Int64(keyEpoch) == nil || Int64(counter) == nil)
        } header: {
            Text("Your current recovery kit")
        } footer: {
            Text("The old iPhone handed its key over. Your kit confirms that you move the keys: the code stays on this iPhone.")
        }
    }

    private func binding(_ number: Int) -> Binding<String> {
        Binding(get: { typed[number] ?? "" }, set: { typed[number] = $0 })
    }

    private func waitForHandoff() async {
        isRefused = false
        guard let answer = try? await pairing.waitForHandoff(takeover, pause: { try await Task.sleep(for: .seconds(3)) }) else {
            return
        }
        handedOver = answer
        isRefused = !answer
    }

    private func prepare() async {
        failure = nil
        guard let parsed = try? RecoveryCode(parsing: code), let epoch = Int64(keyEpoch), let count = Int64(counter) else {
            failure = "This is not a recovery code. Check what you wrote down."
            return
        }
        isWorking = true
        defer { isWorking = false }
        do {
            prepared = try await pairing.prepareHandoff(takeover, code: parsed, minKeyEpoch: epoch, minCounter: count)
            code = ""
        } catch {
            failure = RecoveryKitEntryView.text(for: error)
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
            try await pairing.finishHandoff(
                takeover, prepared, typed: typed, slotFolder: try PhoneKeysFolder.url(),
                protectedDataAvailable: UIApplication.shared.isProtectedDataAvailable, timeConfirmation: confirmation)
            isDone = true
        } catch PhoneManifestSigningError.askOwner(let asked) {
            question = asked
        } catch PhoneRecoveryRefusal.newCodeNotConfirmed {
            failure = "These groups do not match the new code. Check what you wrote down."
        } catch PhoneRecoveryRefusal.refused {
            failure = "The server refused the move: the kit is not the current one, the phone keys are frozen, a recovery or a new kit waits, or the old iPhone's handoff ended. Nothing changed."
        } catch PhoneSendFailure.mayHaveArrived {
            // The page says so for as long as that is open.
        } catch {
            failure = "The move was not sent. Try again."
        }
    }

    private static func date(_ question: TimeQuestion) -> String {
        Date(timeIntervalSince1970: Double(question.datedAtMs) / 1000).formatted(date: .complete, time: .shortened)
    }
}
