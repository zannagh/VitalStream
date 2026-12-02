import SwiftUI
import VitalStreamKit

/// How much may upload over mobile data, a hotspot or in Low Data Mode.
struct MobileDataSection: View {
    @State private var setting = MobileDataStore.setting

    var body: some View {
        Section {
            Picker("Upload over mobile data", selection: $setting) {
                ForEach(MobileDataSetting.allCases, id: \.self) { option in
                    Text(option.title).tag(option)
                }
            }
            .onChange(of: setting) { _, value in
                MobileDataStore.setting = value
                Task { await AppServices.shared.coordinator.sync() }
            }
            Text("""
                Off: nothing uploads until you are on Wi-Fi. Recent only: the last 14 days go over mobile data and your \
                history waits for Wi-Fi or charging. Everything: all of it goes over mobile data. Low Data Mode and \
                hotspots count as mobile data.
                """)
                .font(.footnote).foregroundStyle(.secondary)
        } header: {
            Label("Mobile data", systemImage: "antenna.radiowaves.left.and.right")
        }
    }
}
