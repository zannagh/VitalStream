import SwiftUI
import VitalStreamKit

struct PairedView: View {
    let record: PairingRecord

    var body: some View {
        Form {
            // First, so the status is on screen without scrolling.
            SyncStatusSection(record: record)
            NoticeSection()
            WriteQueueSection(queue: AppServices.shared.writes)
            SyncSections()
            Section {
                NoticesLink(center: AppServices.shared.notices)
                NavigationLink {
                    SettingsView(record: record)
                } label: {
                    Label("Settings", systemImage: "gearshape")
                }
            } footer: {
                Text("Paired with \(record.server.host).")
            }
        }
        .privacyCover()
    }
}
