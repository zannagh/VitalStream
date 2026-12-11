import SwiftUI
import VitalStreamKit

/// One screen per pairing state.
struct RootView: View {
    @Environment(PairingStore.self) private var pairing
    @Environment(\.scenePhase) private var scenePhase

    var body: some View {
        content
        .task { pairing.load() }
        .onChange(of: AppServices.shared.lock.showsCover, initial: true) {
            AppServices.shared.lockPresenter.refresh()
        }
        .onChange(of: scenePhase, initial: true) {
            AppServices.shared.lock.scenePhaseChanged(scenePhase)
            AppServices.shared.lockPresenter.refresh()
            if scenePhase == .active {
                pairing.load()
                // Syncs now and every five minutes while the app is open.
                AppServices.shared.coordinator.startForeground()
            } else if scenePhase == .background {
                AppServices.shared.coordinator.stopForeground()
                if AppServices.shared.consent.isGiven {
                    AppServices.shared.background.scheduleAll()
                }
            }
        }
    }

    @ViewBuilder
    private var content: some View {
        // The demo is only offered before pairing and held in memory only.
        if let demo = pairing.demo {
            DemoRootView(session: demo, health: demoHealth) { pairing.leaveDemo() }
        } else {
            NavigationStack {
                screen
                    .navigationTitle("VitalStream")
                    .navigationBarTitleDisplayMode(.inline)
            }
        }
    }

    @ViewBuilder
    private var screen: some View {
        switch pairing.state {
        case .loading:
            ProgressView()
                .accessibilityLabel("Loading")
        case .unavailable:
            UnavailableView()
        case .enterServer:
            ServerEntryView { pairing.enterDemo() }
        case .confirmPairing(let proposal), .enrolling(let proposal):
            ConfirmPairingView(proposal: proposal)
        case .confirmSetup(let proposal), .enrollingSetup(let proposal):
            ConfirmSetupView(proposal: proposal)
        case .confirmRecovery(let proposal), .enrollingRecovery(let proposal):
            ConfirmRecoveryView(proposal: proposal)
        case .settingUp(let record):
            SetupView(record: record)
        case .paired(let record):
            PairedView(record: record)
        case .recovering(let record):
            RecoveryView(record: record)
        }
    }

    /// Health in the demo: the system's read-access sheet and whether it was asked, read on this iPhone. No sync starts.
    private var demoHealth: DemoHealth {
        DemoHealth(
            groups: {
                await HealthGroupSummary.make(
                    types: HealthTypeCatalog.names(optedIn: OptInStore.groups), inventory: AppServices.shared.healthInventory())
            },
            ask: { try? await AppServices.shared.requestReadAccessForDemo() })
    }
}
