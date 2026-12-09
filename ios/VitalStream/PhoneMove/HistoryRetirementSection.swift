import LocalAuthentication
import SwiftUI
import VitalStreamKit

/// The history re-sync's last step, while this iPhone holds the account's keys (docs/phone-keys.md, S3). Deleting is
/// offered only for a group this iPhone read in full under its keys, with records of every type the server still holds,
/// and whose count is exactly what this iPhone expects after its own reseals (`HistoryOffer`); otherwise the section says
/// why. Nothing is deleted without the owner's tap and Face ID; "Keep them" leaves them on the server for this key epoch.
struct HistoryRetirementSection: View {
    let record: PairingRecord

    @State private var status: PhoneHistoryStatus?
    @State private var rows: [HistoryRow] = []
    @State private var failure: String?
    @State private var done: String?
    @State private var isWorking = false

    var body: some View {
        Group {
            if !rows.isEmpty || done != nil {
                Section {
                    ForEach(rows) { row in
                        VStack(alignment: .leading, spacing: 6) {
                            Text("\(row.group.group): \(row.group.olderSamples) records from before the move")
                            explanation(row.offer)
                            if row.offer == .offer {
                                HStack {
                                    Button("Delete them", role: .destructive) { Task { await retire(row.group) } }
                                    Button("Keep them") { keep(row.group) }
                                }
                                .disabled(isWorking)
                            }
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
                    Text("This iPhone sent your history again under its keys. The server still holds these records from before the move, but Health on this iPhone no longer has them: they were pruned, or came from another phone. Deleting them can be undone on the web for seven days (Security, Retired history). Kept, they stay on the server under the old keys, which only this iPhone's kept history keys open; there is no export for this account yet.")
                }
            }
        }
        .task { await load() }
    }

    @ViewBuilder
    private func explanation(_ offer: HistoryOffer) -> some View {
        switch offer {
        case .offer, .nothingLeft:
            EmptyView()
        case .stillReading:
            Text("This iPhone is still sending its history again. Nothing is offered before it has read all of it.").font(.caption)
        case .notRead(let types):
            Text("Health gave this iPhone no records of \(types.joined(separator: ", ")) from other apps or devices, or none as old as the server's. If VitalStream may not read them, allow it in Health: nothing is offered until it has read them.").font(.caption)
        case .mismatch(let server, let expected):
            Text("The server holds \(server), this iPhone expected \(expected). Nothing is offered while they differ.").font(.caption)
        }
    }

    private func load() async {
        guard let found = try? AppServices.shared.pairing.historyControl(record: record),
              let current = try? await found.control.status()
        else {
            rows = []
            return
        }
        status = current
        let progress = AppServices.shared.historyResync
        rows = current.groups
            .filter { $0.olderSamples > 0 && !Self.isKept($0.group, keyEpoch: current.keyEpoch) }
            .map { HistoryRow(group: $0, offer: HistoryOffer.decide($0, keyEpoch: current.keyEpoch, progress: progress)) }
    }

    private static func keptKey(_ group: String) -> String { "historyKept.\(group)" }

    private static func isKept(_ group: String, keyEpoch: Int64) -> Bool {
        UserDefaults.standard.object(forKey: keptKey(group)) as? Int64 == keyEpoch
    }

    private func keep(_ group: PhoneHistoryStatus.Group) {
        guard let status else {
            return
        }
        UserDefaults.standard.set(status.keyEpoch, forKey: Self.keptKey(group.group))
        rows.removeAll { $0.group.group == group.group }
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
        else {
            failure = "Not deleted: Face ID was cancelled."
            return
        }
        do {
            guard let found = try AppServices.shared.pairing.historyControl(record: record) else {
                return
            }
            let retired = try await found.control.retire(
                group, of: status, userId: found.userId, slotFolder: try PhoneMoveView.folder(),
                protectedDataAvailable: UIApplication.shared.isProtectedDataAvailable, owner: owner)
            if retired == group.olderSamples {
                done = "\(retired) records deleted. They can be brought back on the web for seven days."
            } else {
                failure = "The server deleted \(retired) records, not the \(group.olderSamples) shown. Check Security, Retired history on the web, and restore them if they are not what you meant."
            }
        } catch PhoneHistoryError.changed {
            failure = "The records changed since they were shown. Look again before deleting."
        } catch {
            failure = "The records could not be deleted. Try again."
        }
        await load()
    }
}

/// One group in the section, with what may be offered for it.
private struct HistoryRow: Identifiable {
    let group: PhoneHistoryStatus.Group
    let offer: HistoryOffer

    var id: String { group.group }
}
