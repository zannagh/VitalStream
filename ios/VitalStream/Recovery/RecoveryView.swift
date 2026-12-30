import SwiftUI
import VitalStreamKit

/// This app is the account's recovery device: the owner enters the kit of the lost phone, writes down a new kit, and the
/// server carries the recovery out 24 hours later unless the old phone or the web cancels it.
struct RecoveryView: View {
    let record: PairingRecord

    @Environment(PairingStore.self) private var pairing
    @Environment(\.scenePhase) private var scenePhase
    @State private var stage: RecoveryLook?
    @State private var prepared: PhoneRecoveryPrepared?
    @State private var failure: String?
    @State private var isWorking = false
    @State private var handoff: PhoneHandoffTakeover?

    var body: some View {
        Form {
            NoticeSection()
            Section {
                ScreenHeader(
                    symbol: "arrow.triangle.2.circlepath", title: "Recover your keys",
                    message: "With the recovery kit of your lost iPhone, this iPhone takes over its keys.")
            }
            content
            if let failure {
                Section { Text(failure).foregroundStyle(.red) }
            }
        }
        .privacyCover()
        .task { await look() }
        .onChange(of: scenePhase) {
            // Not while the owner enters the kit: a failed look would take what they typed.
            if scenePhase == .active, let stage, stage != .enterKit {
                Task { await look() }
            }
        }
        .sheet(
            isPresented: Binding(get: { handoff != nil }, set: { if !$0 { handoff = nil } }),
            onDismiss: { Task { await look() } }
        ) {
            if let handoff {
                NewPhoneHandoffView(takeover: handoff)
            }
        }
    }

    @ViewBuilder
    private var content: some View {
        switch stage {
        case nil, .left?:
            Section { ProgressView("Asking the server") }
        case .enterKit?:
            if let prepared {
                RecoveryNewKitView(prepared: prepared) {
                    self.prepared = nil
                    stage = .waiting
                }
            } else {
                Section {
                    Button("My old iPhone still works: move from it", systemImage: "iphone.and.arrow.forward") {
                        Task { await startHandoff() }
                    }
                } footer: {
                    Text("The old iPhone scans a code here and hands over; your recovery kit confirms it.")
                }
                RecoveryKitEntryView(flow: pairing.phoneRecoveryFlow(), record: record) { prepared = $0 }
                leave
            }
        case .waiting?:
            waiting
        case .tryAgain(let reason)?:
            Section {
                Text(reason)
                Button("Try again", systemImage: "arrow.clockwise") { Task { await look() } }
                    .disabled(isWorking)
            }
        }
    }

    @ViewBuilder
    private var waiting: some View {
        Section {
            Text("The recovery waits 24 hours from when you sent it. Your old iPhone and the server's web page can cancel it in that time; both were told.")
            Button("Check now", systemImage: "arrow.clockwise") { Task { await look() } }
                .disabled(isWorking)
            Button("Cancel the recovery", role: .destructive) { Task { await cancel() } }
                .disabled(isWorking)
        } footer: {
            Text("Keep the new recovery kit you wrote down: once the recovery is carried out, only it opens the keys.")
        }
    }

    private var leave: some View {
        Section {
            Button("Stop recovering on this iPhone", role: .destructive) { leaveNow() }
                .disabled(isWorking || pairing.isRecoveryBusy)
        } footer: {
            Text("This iPhone forgets that it may recover the account. The server ends it a week after it was added, or remove it on the web page sooner.")
        }
    }

    private func startHandoff() async {
        do {
            handoff = try await pairing.startHandoff()
        } catch {
            failure = "The server could not be asked. Try again in a moment."
        }
    }

    // The store decides on this iPhone whether leaving is harmless, and says why not.
    private func leaveNow() {
        guard let folder = try? PhoneKeysFolder.url() else {
            failure = "This iPhone's key folder cannot be used now. Unlock this iPhone and try again."
            return
        }
        pairing.leaveRecovery(slotFolder: folder, protectedDataAvailable: UIApplication.shared.isProtectedDataAvailable)
    }

    private func look() async {
        guard !isWorking else { return }
        isWorking = true
        defer { isWorking = false }
        failure = nil
        do {
            stage = await pairing.lookAtRecovery(
                slotFolder: try PhoneKeysFolder.url(), protectedDataAvailable: UIApplication.shared.isProtectedDataAvailable)
        } catch {
            stage = .tryAgain("This iPhone's key folder cannot be used now. Unlock this iPhone and try again.")
        }
    }

    private func cancel() async {
        isWorking = true
        let cancelled: RecoveryCancel
        do {
            cancelled = try await pairing.cancelRecovery(
                slotFolder: try PhoneKeysFolder.url(),
                protectedDataAvailable: UIApplication.shared.isProtectedDataAvailable)
        } catch {
            isWorking = false
            failure = "The recovery could not be cancelled. Try again."
            return
        }
        isWorking = false
        // It may have been carried out just before: then this iPhone holds the keys.
        await look()
        if cancelled == .notWaiting {
            failure = "The server says that no recovery waits, but not whether it was carried out. The keys stay on this iPhone."
        }
    }
}
