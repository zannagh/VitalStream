import SwiftUI
import VitalStreamKit

/// The items waiting for the owner, on the paired screen.
struct WriteQueueSection: View {
    let queue: WriteQueue

    @Environment(PairingStore.self) private var pairing

    var body: some View {
        Section {
            if let reason = queue.blocked {
                Text("Writes are stopped. \(reason) Pair this iPhone again to continue.").foregroundStyle(.red)
                Button("Pair again", role: .destructive) {
                    Task { await pairing.changeServer() }
                }
            } else if queue.pending.isEmpty {
                Text("Nothing waits for you.").foregroundStyle(.secondary)
            }
            ForEach(queue.pending) { write in
                NavigationLink {
                    WriteDetailView(write: write, queue: queue)
                } label: {
                    let description = WriteDescription(write: write)
                    VStack(alignment: .leading, spacing: 2) {
                        Text(description.headline)
                        Text("Asked by \(write.consumer)").font(.footnote).foregroundStyle(.secondary)
                    }
                }
            }
        } header: {
            Text("Writes to Apple Health")
        } footer: {
            Text("Apps you connected to your server may ask to add data. Nothing is written until you confirm it here, or you have confirmed that app and type before.")
        }
    }
}
