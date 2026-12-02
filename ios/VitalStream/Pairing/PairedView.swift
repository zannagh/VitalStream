import SwiftUI
import VitalStreamKit

struct PairedView: View {
    let record: PairingRecord

    var body: some View {
        Form {
            NoticeSection()
            WriteQueueSection(queue: AppServices.shared.writes)
            SyncSections(record: record)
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
