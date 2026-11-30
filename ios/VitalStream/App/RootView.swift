import SwiftUI
import VitalStreamKit

/// One screen per pairing state.
struct RootView: View {
    @Environment(PairingStore.self) private var pairing
    @Environment(\.scenePhase) private var scenePhase

    var body: some View {
        NavigationStack {
            screen
                .navigationTitle("VitalStream")
                .navigationBarTitleDisplayMode(.inline)
        }
        .task { pairing.load() }
        .onChange(of: scenePhase) {
            if scenePhase == .active {
                pairing.load()
            }
        }
    }

    @ViewBuilder
    private var screen: some View {
        switch pairing.state {
        case .loading:
            ProgressView()
        case .unavailable:
            UnavailableView()
        case .enterServer:
            ServerEntryView()
        case .confirmServer(let server):
            ConfirmServerView(server: server)
        case .signIn(let server):
            SignInView(server: server)
        case .passphrase(let server):
            PassphraseView(server: server)
        case .confirmPairing(let proposal), .enrolling(let proposal):
            ConfirmPairingView(proposal: proposal)
        case .paired(let record):
            PairedView(record: record)
        }
    }
}
