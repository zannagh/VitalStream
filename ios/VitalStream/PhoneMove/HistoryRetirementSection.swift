import LocalAuthentication
import SwiftUI
import VitalStreamKit

/// The history re-sync's last step, while this iPhone holds the account's keys (docs/phone-keys.md, S3). Once it has sent
/// its history again under its keys, what the server still holds from before the move is what Health no longer has on
/// this iPhone. Each such group is shown with its count; deleting asks for Face ID and can be undone on the web for seven
/// days. Nothing is deleted without the owner's tap.
struct HistoryRetirementSection: View {
    let record: PairingRecord

    @State private var status: PhoneHistoryStatus?
    @State private var retirable: [PhoneHistoryStatus.Group] = []
    @State private var failure: String?
    @State private var done: String?
    @State private var isWorking = false

    var body: some View {
        Group {
            if !retirable.isEmpty || done != nil {
                Section {
                    ForEach(retirable) { group in
                        VStack(alignment: .leading, spacing: 6) {
                            Text("\(group.group): \(group.olderSamples) records from before the move")
                            Button("Delete them", role: .destructive) { Task { await retire(group) } }
                                .disabled(isWorking)
                        }
                    }
                    if let done {
                        Text(done)
                    }
                    if let failure {
                        Text(failure).foregroundStyle(.red)
                    }
                } header: {
                    Text("Records Health no longer has")
                } footer: {
                    Text("This iPhone sent your history again under its keys. The server still holds these records from before the move, but Health on this iPhone no longer has them: they were pruned, or came from another phone. Deleting them can be undone on the web for seven days (Security, Retired history).")
                }
            }
        }
        .task { await load() }
    }

    private func load() async {
        guard let found = try? AppServices.shared.pairing.historyControl(record: record),
              let current = try? await found.control.status()
        else {
            retirable = []
            return
        }
        status = current
        retirable = current.retirable(resentEpoch: AppServices.shared.historyResentEpoch)
    }

    private func retire(_ group: PhoneHistoryStatus.Group) async {
        (failure, done) = (nil, nil)
        isWorking = true
        defer { isWorking = false }
        guard let status else {
            return
        }
        let owner = LAContext()
        defer { owner.invalidate() }
        guard (try? await owner.evaluatePolicy(.deviceOwnerAuthentication, localizedReason: "Delete \(group.olderSamples) old records")) == true
        else { return }
        do {
            guard let found = try AppServices.shared.pairing.historyControl(record: record) else {
                return
            }
            let retired = try await found.control.retire(
                group, of: status, userId: found.userId, slotFolder: try PhoneMoveView.folder(),
                protectedDataAvailable: UIApplication.shared.isProtectedDataAvailable, owner: owner)
            done = "\(retired) records deleted. They can be brought back on the web for seven days."
        } catch PhoneHistoryError.changed {
            failure = "The records changed since they were shown. Look again before deleting."
        } catch {
            failure = "The records could not be deleted. Try again."
        }
        await load()
    }
}
