import SwiftUI
import VitalStreamKit

/// This app is the account's recovery device: the owner enters the kit of the lost phone, writes down a new kit, and the
/// server carries the recovery out 24 hours later unless the old phone or the web cancels it.
struct RecoveryView: View {
    let record: PairingRecord

    @Environment(PairingStore.self) private var pairing
    @State private var stage: PhoneRecoveryStage?
    @State private var prepared: PhoneRecoveryPrepared?
    @State private var failure: String?
    @State private var isWorking = false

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
    }

    @ViewBuilder
    private var content: some View {
        switch stage {
        case nil:
            Section { ProgressView("Asking the server") }
        case .enterKit?:
            if let prepared {
                RecoveryNewKitView(prepared: prepared, flow: pairing.phoneRecoveryFlow(), phoneId: record.deviceId) {
                    self.prepared = nil
                    stage = .waiting
                }
            } else {
                RecoveryKitEntryView(flow: pairing.phoneRecoveryFlow(), phoneId: record.deviceId) { prepared = $0 }
                leave
            }
        case .waiting?:
            waiting
        case .done?:
            Section {
                Text("This iPhone holds the account's keys now. The old iPhone was unpaired. This app syncs again once sync works with keys on the phone.")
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
            Button("Stop recovering on this iPhone", role: .destructive) { pairing.endRecovery() }
        } footer: {
            Text("This iPhone forgets that it may recover the account. The server ends it a week after it was added, or remove it on the web page sooner.")
        }
    }

    private func look() async {
        isWorking = true
        defer { isWorking = false }
        do {
            stage = try await pairing.phoneRecoveryFlow().stage(
                phoneId: record.deviceId, slotFolder: try PhoneMoveView.folder(),
                protectedDataAvailable: UIApplication.shared.isProtectedDataAvailable)
            failure = nil
        } catch DeviceSessionError.unpaired {
            pairing.endRecovery(notice: "The server no longer knows this iPhone as the recovery device. It was removed on the web, or its week is over.")
        } catch {
            stage = stage ?? .enterKit
            failure = "The server could not be asked. Try again in a moment."
        }
    }

    private func cancel() async {
        isWorking = true
        defer { isWorking = false }
        do {
            _ = try await pairing.phoneRecoveryFlow().cancel(
                slotFolder: try PhoneMoveView.folder(), protectedDataAvailable: UIApplication.shared.isProtectedDataAvailable)
            stage = .enterKit
        } catch {
            failure = "The recovery could not be cancelled. Try again."
        }
    }
}
