import LocalAuthentication
import SwiftUI
import VitalStreamKit

/// Turns context data on for the account whose keys this iPhone holds: after Face ID it makes the location and device
/// keys, keeps them with the other keys, and signs a new key list that names them. Shown while the switch is on and the
/// account does not list them yet.
struct ContextAccountRow: View {
    let activation: ContextGroupsActivation
    /// Called once the account lists the groups.
    let done: () -> Void

    @State private var isWorking = false
    @State private var failure: String?
    @State private var question: TimeQuestion?

    var body: some View {
        Button("Turn on for your account") {
            start(nil)
        }
        .disabled(isWorking)
        .alert(
            question.map { "Is it \(Date(timeIntervalSince1970: Double($0.datedAtMs) / 1000).formatted(date: .complete, time: .shortened))?" } ?? "",
            isPresented: Binding(get: { question != nil }, set: { if !$0 { question = nil } })
        ) {
            Button("Yes") { answer() }
            Button("No", role: .cancel) { failure = "Set this iPhone's date and time, then try again." }
        }
        Text("""
            Your keys are on this iPhone, so only it can turn this on for your account: it makes the keys for location and \
            device data and adds them to your account's key list, with Face ID. Your recovery kit and a new iPhone get \
            them like your other keys. Turning the switch above off later stops recording on this iPhone; the account keeps \
            the keys, so API keys and webhooks you allowed to read this data keep it.
            """)
            .font(.footnote).foregroundStyle(.secondary)
        if let failure {
            Text(failure).font(.footnote).foregroundStyle(.red)
        }
    }

    private func answer() {
        guard let asked = question else { return }
        question = nil
        start(asked.answered(atMs: Int64(Date().timeIntervalSince1970 * 1000)))
    }

    // Marked working before the task starts, so a second tap cannot ask for Face ID again meanwhile.
    private func start(_ confirmation: OwnerTimeConfirmation?) {
        guard !isWorking else { return }
        isWorking = true
        Task { await run(confirmation) }
    }

    private func run(_ confirmation: OwnerTimeConfirmation?) async {
        failure = nil
        defer { isWorking = false }
        let owner = LAContext()
        defer { owner.invalidate() }
        let reason = "Turn on location and device data for your account"
        guard (try? await owner.evaluatePolicy(.deviceOwnerAuthentication, localizedReason: reason)) == true else { return }
        do {
            try await activation.turnOn(
                slotFolder: try PhoneMoveView.folder(), protectedDataAvailable: UIApplication.shared.isProtectedDataAvailable,
                owner: owner, timeConfirmation: confirmation)
            done()
        } catch PhoneManifestSigningError.askOwner(let asked) {
            question = asked
        } catch CredentialReapprovalError.newKitWaiting {
            failure = "A new recovery kit waits its 24 hours. Turn this on once it is carried out or cancelled."
        } catch DeviceSessionError.conflict, APIError.status(409) {
            failure = "The server refused the change to your account's key list. Try again later; if it keeps refusing, update the app."
        } catch APIError.status(403) {
            failure = "The server did not take this from this iPhone: only the iPhone that holds your account's keys can turn it on."
        } catch {
            failure = "It did not go through. Try again; it sends the same keys again."
        }
    }
}
