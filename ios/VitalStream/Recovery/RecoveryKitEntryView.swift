import SwiftUI
import VitalStreamKit

/// The lost iPhone's recovery kit: the code and the two numbers. Nothing leaves this iPhone here; the code only opens what
/// the server holds sealed.
struct RecoveryKitEntryView: View {
    let flow: PhoneRecoveryFlow
    let record: PairingRecord
    let onPrepared: (PhoneRecoveryPrepared) -> Void

    @State private var code = ""
    @State private var keyEpoch = ""
    @State private var counter = ""
    @State private var failure: String?
    @State private var isWorking = false

    var body: some View {
        Section {
            SecureField("Recovery code", text: $code)
                .textInputAutocapitalization(.characters)
                .autocorrectionDisabled()
                .font(.body.monospaced())
            TextField("Key epoch", text: $keyEpoch).keyboardType(.numberPad)
            TextField("Counter", text: $counter).keyboardType(.numberPad)
        } header: {
            Text("From the recovery kit")
        } footer: {
            Text("The code and both numbers, as written down when the keys moved to the lost iPhone or it last made a new code.")
        }
        if let failure {
            Section { Text(failure).foregroundStyle(.red) }
        }
        Section {
            Button("Open the keys") { Task { await open() } }
                .disabled(isWorking || code.isEmpty || Int64(keyEpoch) == nil || Int64(counter) == nil)
            if isWorking {
                ProgressView("Opening")
            }
        }
    }

    private func open() async {
        failure = nil
        guard let parsed = try? RecoveryCode(parsing: code), let epoch = Int64(keyEpoch), let count = Int64(counter) else {
            failure = "This is not a recovery code. Check what you wrote down."
            return
        }
        isWorking = true
        defer { isWorking = false }
        do {
            onPrepared(try await flow.prepare(
                code: parsed, userId: record.accountId, phoneId: record.deviceId, minKeyEpoch: epoch, minCounter: count))
            code = ""
        } catch {
            failure = Self.text(for: error)
        }
    }

    static func text(for error: Error) -> String {
        switch error {
        case PhoneRecoveryRefusal.wrongCode: "This code does not open the account's keys. Check what you wrote down."
        case PhoneRecoveryRefusal.kitNumbersMissing: "Enter both numbers from the kit."
        case PhoneManifestRefusal.rollback:
            "The server offers keys older than your kit. Do not go on; ask the server's operator."
        case PhoneRecoveryRefusal.notTheAccountsSeal, PhoneRecoveryRefusal.keysDoNotFit:
            "What the server holds does not fit this account's keys. Do not go on; ask the server's operator."
        case PhoneRecoveryRefusal.notRecoveryDevice: "The server does not let this iPhone recover the account."
        default: "The keys could not be opened. Try again in a moment."
        }
    }
}
