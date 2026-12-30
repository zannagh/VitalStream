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
    @State private var leaving: RecoveryLeaveCase?
    /// The move's page was closed to leave the recovery.
    @State private var leavesAfterHandoff = false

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
            if let stage, stage != .left, prepared == nil || pairing.hasFailedSend {
                leave
            }
        }
        .privacyCover()
        .task { await look() }
        .onChange(of: scenePhase) {
            // Not while the owner enters the kit: a failed look would take what they typed. After a send without an answer
            // it looks, and the page stays unless the server carried the recovery out.
            if scenePhase == .active, let stage, stage != .enterKit || pairing.mayHaveSent {
                Task { await look() }
            }
        }
        .sheet(isPresented: Binding(get: { leaving != nil }, set: { if !$0 { leaving = nil } })) {
            if let leaving {
                LeaveRecoveryView(leaveCase: leaving, host: record.server.host)
            }
        }
        .sheet(
            isPresented: Binding(get: { handoff != nil }, set: { if !$0 { handoff = nil } }),
            onDismiss: { Task { await afterHandoff() } }
        ) {
            if let handoff {
                NewPhoneHandoffView(takeover: handoff) {
                    leavesAfterHandoff = true
                    self.handoff = nil
                }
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
                RecoveryKitEntryView { prepared = $0 }
            }
        case .waiting?:
            waiting
        case .sentWithoutAnswer?:
            sentWithoutAnswer
        case .obstacle(let obstacle)?:
            RecoveryObstacleSection(
                obstacle: obstacle, host: record.server.host, lastAnswer: pairing.recoveryLastAnswer, isWorking: isWorking
            ) { Task { await look(onTap: true) } }
        case .tryAgain(let reason)?:
            Section {
                Text(reason)
                Button("Try again", systemImage: "arrow.clockwise") { Task { await look(onTap: true) } }
                    .disabled(isWorking)
            }
        }
    }

    @ViewBuilder
    private var waiting: some View {
        Section {
            Text("The recovery waits 24 hours from when you sent it. Your old iPhone and the server's web page can cancel it in that time; both were told.")
            Button("Check now", systemImage: "arrow.clockwise") { Task { await look(onTap: true) } }
                .disabled(isWorking)
            Button("Cancel the recovery", role: .destructive) { Task { await cancel() } }
                .disabled(isWorking)
        } footer: {
            Text("Keep the new recovery kit you wrote down: once the recovery is carried out, only it opens the keys.")
        }
    }

    // The app was closed since: the opened kit is gone, so the same change cannot be sent again.
    private var sentWithoutAnswer: some View {
        Section {
            WarningRow(text: "The new keys may have reached the server. No answer came.")
            Text("Keep both recovery kits, the old one and the new one.")
            Text("If they arrived, a recovery is carried out 24 hours after you sent it, a move at once. This iPhone shows it here.")
            Button("Check now", systemImage: "arrow.clockwise") { Task { await look(onTap: true) } }
                .disabled(isWorking)
            Button("Cancel the recovery", role: .destructive) { Task { await cancel() } }
                .disabled(isWorking)
        } footer: {
            Text("If nothing has changed after 24 hours, leave this recovery. You can then start again with a new recovery QR code.")
        }
    }

    private var leave: some View {
        Section {
            Button("Leave this recovery…") { startLeaving() }
                .disabled(isWorking || pairing.isRecoveryBusy)
        } footer: {
            if stage == .obstacle(.noAnswer) {
                Text("For when the server is not coming back, or you want to use the app without it for now.")
            }
        }
    }

    private func startHandoff() async {
        do {
            handoff = try await pairing.startHandoff()
        } catch {
            failure = "The server could not be asked. Try again in a moment."
        }
    }

    private func afterHandoff() async {
        let leaves = leavesAfterHandoff
        leavesAfterHandoff = false
        await look()
        // The look may have found that this iPhone holds the keys: then there is nothing to leave.
        if leaves, case .recovering = pairing.state {
            startLeaving()
        }
    }

    // Decided at the tap, on this iPhone alone: which page asks.
    private func startLeaving() {
        failure = nil
        pairing.clearNotice()
        let leaveCase = (try? PhoneKeysFolder.url()).map {
            pairing.recoveryLeaveCase(slotFolder: $0, protectedDataAvailable: UIApplication.shared.isProtectedDataAvailable)
        }
        guard let leaveCase, leaveCase != .unavailable else {
            failure = "This iPhone's key store cannot be used now. Unlock this iPhone and try again."
            return
        }
        leaving = leaveCase
    }

    // Without a tap the server is not asked again once it refused this iPhone.
    private func look(onTap: Bool = false) async {
        guard !isWorking else { return }
        isWorking = true
        defer { isWorking = false }
        failure = nil
        do {
            let answer = await pairing.lookAtRecovery(
                slotFolder: try PhoneKeysFolder.url(), protectedDataAvailable: UIApplication.shared.isProtectedDataAvailable,
                onTap: onTap)
            // The page with the new kit and "Send it again" stays while nobody knows whether the send arrived.
            stage = prepared != nil && pairing.mayHaveSent && answer != .left ? .enterKit : answer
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
            failure = "The server says that no recovery waits, but not whether it was carried out. The keys stay on this iPhone. You can leave the recovery below; it is then set aside with them."
        }
    }
}
