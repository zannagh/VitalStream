import SwiftUI
import VitalStreamKit

/// The history re-sync's progress while this iPhone holds the account's keys (docs/phone-keys.md, S3 and S4): per data
/// group, whether its history is still being read, waits for some series, or was read in full, and how many records the
/// server held from before the move that this iPhone sealed again.
struct HistoryResyncSection: View {
    @State private var progress: HistoryResyncProgress?

    var body: some View {
        Group {
            if let progress, !progress.groups.isEmpty {
                Section {
                    ForEach(progress.stages, id: \.group) { row in
                        VStack(alignment: .leading, spacing: 4) {
                            Text(row.group).font(.headline)
                            Text(Self.text(row.stage)).font(.caption)
                        }
                    }
                } header: {
                    Text("History under this iPhone's keys")
                } footer: {
                    Text("Once per key change this iPhone sends all of your history again under its keys. Records the server still holds from before stay readable to this iPhone meanwhile.")
                }
            }
        }
        .task { progress = AppServices.shared.historyResync }
    }

    static func text(_ stage: GroupResyncStage) -> String {
        switch stage {
        case let .reading(read, resealed, baseline):
            "Reading: \(read) records so far; \(resealed) of \(baseline) from before the move sent again."
        case let .waiting(types, resealed, baseline):
            "Read, except some series of \(types.joined(separator: ", ")), which are read again later; \(resealed) of \(baseline) from before sent again."
        case let .readInFull(read, resealed, baseline):
            "Read in full: \(read) records; \(resealed) of \(baseline) from before the move sent again."
        }
    }
}
