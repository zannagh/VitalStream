import CoreLocation
import SwiftUI
import VitalStreamKit

/// Opt-in location points and device events. Off until turned on here, and the account must list the location and
/// device keys too: turned on from this iPhone when it holds the keys (`ContextAccountRow`), else on the web.
struct ContextDataSection: View {
    let record: PairingRecord

    @State private var isOn = ContextSettings.isEnabled
    @State private var accountAllows = ContextSettings.accountAllows
    /// Set only when this iPhone holds the account's keys (its key file exists).
    @State private var activation: ContextGroupsActivation?
    @State private var showsName = ContextSettings.showsNetworkName
    @State private var authorization = AppServices.shared.context.authorization
    @State private var routesNotAsked = false

    var body: some View {
        Section {
            Toggle("Record location and device events", isOn: $isOn)
                .onChange(of: isOn) { _, on in
                    ContextSettings.isEnabled = on
                    if on {
                        AppServices.shared.context.requestWhenInUse()
                        AppServices.shared.context.apply()
                        // Workout routes, read only for a workout's start and end: Health asks for that type alone.
                        Task { await allowWorkoutRoutes() }
                    } else {
                        AppServices.shared.context.turnOff()
                    }
                    Task { await AppServices.shared.coordinator.sync() }
                }
            Text("""
                Records where this iPhone is after a significant move or a visit, during walks and rides if you choose \
                a preset below, when it joins \
                or leaves a Wi-Fi network, when it starts or stops charging, and where a workout with a route started \
                and ended (also when routes are not synced). It is sealed on this iPhone like your \
                health data and sent with the normal sync. Turning this off stops recording on this iPhone and erases \
                what has not been sent; what is on the server stays until you delete it on the server's web page.
                """)
                .font(.footnote).foregroundStyle(.secondary)
            switch ContextDataSetting(isOn: isOn, accountAllows: accountAllows, holdsKeys: activation != nil) {
            case .needsAccountOnPhone:
                if let activation {
                    ContextAccountRow(activation: activation) { accountOn() }
                }
            case .needsAccountOnWeb:
                Text("It also needs to be turned on for your account on the server's web page.")
                    .font(.footnote).foregroundStyle(.secondary)
            case .off, .recording:
                EmptyView()
            }
            if isOn {
                Toggle("Record Wi-Fi network names", isOn: $showsName)
                    .onChange(of: showsName) { _, on in ContextSettings.showsNetworkName = on }
                Text("Off: a network is recorded as an id only this iPhone can make. On: its name is sealed with the event.")
                    .font(.footnote).foregroundStyle(.secondary)
                backgroundRow
                if routesNotAsked {
                    Button("Allow workout routes for workout start/end events") {
                        Task { await allowWorkoutRoutes() }
                    }
                }
                LocationRulesRows()
            }
        } header: {
            Label("Location and device", systemImage: "location")
        }
        .task { routesNotAsked = await AppServices.shared.workoutRoutesNotAsked() }
        .onAppear {
            accountAllows = ContextSettings.accountAllows
            let found = try? AppServices.shared.pairing.contextGroupsActivation(record: record)
            activation = (try? PhoneMoveView.folder()).flatMap { folder in found?.holdsKeys(slotFolder: folder) == true ? found : nil }
        }
    }

    /// The account lists the groups now: the next sync verifies the new manifest, and only that starts recording.
    private func accountOn() {
        Task {
            await AppServices.shared.coordinator.sync()
            accountAllows = ContextSettings.accountAllows
        }
    }

    /// Asks Health for workout routes only, then checks again whether the row is still needed.
    private func allowWorkoutRoutes() async {
        try? await AppServices.shared.allowWorkoutRoutes()
        routesNotAsked = await AppServices.shared.workoutRoutesNotAsked()
    }

    @ViewBuilder
    private var backgroundRow: some View {
        switch authorization {
        case .authorizedAlways:
            Label("Allowed in the background", systemImage: "checkmark.circle").font(.footnote)
        case .denied, .restricted:
            Label("Location is off for VitalStream in Settings, so only Wi-Fi and charging are recorded.", systemImage: "exclamationmark.triangle")
                .font(.footnote)
        default:
            Button("Allow in the background") {
                AppServices.shared.context.requestAlways()
            }
            Text("""
                Lets iOS start VitalStream for a significant move or a visit while it is closed. Without it, points are \
                recorded only while the app is open.
                """)
                .font(.footnote).foregroundStyle(.secondary)
        }
    }
}
