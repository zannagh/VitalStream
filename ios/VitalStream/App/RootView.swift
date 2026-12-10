import SwiftUI
import VitalStreamKit

/// One screen per pairing state.
struct RootView: View {
    @Environment(PairingStore.self) private var pairing
    @Environment(\.scenePhase) private var scenePhase
    /// The demo is only offered before pairing and never stored.
    @State private var isDemo = false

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
        if isDemo {
            DemoRootView { isDemo = false }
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
            ServerEntryView { isDemo = true }
        case .confirmServer(let server):
            ConfirmServerView(server: server)
        case .signIn(let server):
            SignInView(server: server)
        case .passphrase(let server):
            PassphraseView(server: server)
        case .confirmPairing(let proposal), .enrolling(let proposal):
            ConfirmPairingView(proposal: proposal)
        case .confirmSetup(let proposal), .enrollingSetup(let proposal):
            ConfirmSetupView(proposal: proposal)
        case .settingUp(let record):
            SetupView(record: record)
        case .paired(let record):
            PairedView(record: record)
        case .recovering(let record):
            RecoveryView(record: record)
        }
    }
}
