import SwiftUI
import VitalStreamKit

/// Why uploads wait, if they do: the setting, the network and the battery now, and the last stop.
struct UploadStatusSection: View {
    @State private var situation: NetworkSituation?

    private let coordinator = AppServices.shared.coordinator

    var body: some View {
        Section {
            LabeledContent("Upload over mobile data", value: MobileDataStore.setting.title)
            if let situation {
                LabeledContent("Now", value: situation.summary)
                if let reason = UploadPermission.evaluate(setting: MobileDataStore.setting, situation: situation)
                    .waitReason(situation: situation) {
                    Label(reason, systemImage: "clock")
                } else {
                    Label("Nothing waits for the network.", systemImage: "checkmark.circle")
                        .foregroundStyle(.secondary)
                }
            }
            if let stop = coordinator.stop {
                Text(stop.explanation).font(.footnote)
            }
        } header: {
            Label("Uploads", systemImage: "arrow.up.circle")
        }
        .task { situation = await AppServices.shared.conditions.situation() }
    }
}
