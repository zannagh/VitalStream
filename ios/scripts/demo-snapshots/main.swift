import SwiftUI
import VitalStreamKit

// A small iOS app that shows one of the app's own screens, on in-memory data, for `demo-snapshots.sh`. It is compiled
// together with the app's sources (without the app's own entry point) and installed on a simulator that runs without a
// window. Launch argument: `-screen <name>`.

/// The server choice the patched copy of the first screen reads (the script swaps it in for the app's shared one).
@MainActor
enum SnapshotEntry {
    static var choice = SnapshotState.choice(own: nil)
    static var typing = false
    static var bottom = false
}

/// The server section as the first screen shows it: untouched, or the patched copy with an own host typed in.
struct SnapshotChoiceSection: View {
    let choice: ServerChoice

    var body: some View {
        if SnapshotEntry.typing {
            TypedServerChoiceSection(choice: choice)
        } else {
            ServerChoiceSection(choice: choice)
        }
    }
}

/// A screen pushed on the demo's navigation stack, as the overview's links push it.
struct Pushed<Content: View>: View {
    let content: Content
    var showsDemoBanner = true
    @State private var shown = true

    var body: some View {
        NavigationStack {
            Color.clear
                .navigationTitle("VitalStream")
                .navigationBarTitleDisplayMode(.inline)
                .navigationDestination(isPresented: $shown) { content }
        }
        .demoBanner(isShown: showsDemoBanner)
    }
}

@MainActor
struct SnapshotRoot: View {
    static let screens = [
        "entry-default", "entry-bottom", "entry-typing", "entry-own",
        "demo-overview", "demo-diagnostics", "demo-settings", "demo-kit",
        "store-overview", "store-diagnostics", "store-settings", "store-kit",
    ] + SnapshotRecovery.screens
    let name: String
    let session = SnapshotState.demoSession()
    let entryStore = SnapshotState.entryStore()

    init(name: String) {
        self.name = name
        SnapshotEntry.typing = name == "entry-typing"
        SnapshotEntry.bottom = name == "entry-bottom"
        SnapshotEntry.choice = SnapshotState.choice(own: name == "entry-own" ? "https://health.example.org" : nil)
    }

    var body: some View {
        switch name {
        case "entry-default", "entry-bottom", "entry-typing", "entry-own":
            NavigationStack {
                SnapshotEntryView {}
                    .navigationTitle("VitalStream")
                    .navigationBarTitleDisplayMode(.inline)
            }
            // "entry-bottom" is the same screen scrolled to its end, where "Try with sample data" sits.
            .environment(entryStore)
        case "demo-overview":
            DemoRootView(session: session, health: SnapshotState.health) {}
        case "demo-diagnostics":
            Pushed(content: DemoDiagnosticsView(session: session))
        case "demo-settings":
            Pushed(content: DemoSettingsView(health: SnapshotState.health))
        case "demo-kit":
            Pushed(content: DemoKitView())
        case "store-overview":
            DemoRootView(session: session, health: SnapshotState.health, snapshotServer: StoreFixtures.server) {}
        case "store-diagnostics":
            Pushed(content: DemoDiagnosticsView(session: session, showsDemoNote: false), showsDemoBanner: false)
        case "store-settings":
            NavigationStack { StoreSettingsView() }
        case "store-kit":
            Pushed(content: StoreKitView(), showsDemoBanner: false)
        case _ where SnapshotRecovery.screens.contains(name):
            SnapshotRecovery(name: name)
        default:
            Text("Unknown screen \(name)")
        }
    }
}

@main
struct DemoSnapshotApp: App {
    var body: some Scene {
        WindowGroup {
            let args = CommandLine.arguments
            let name = args.firstIndex(of: "-screen").flatMap { args.indices.contains($0 + 1) ? args[$0 + 1] : nil }
            SnapshotRoot(name: name ?? "demo-overview")
                .onAppear { UIApplication.shared.isIdleTimerDisabled = true }
        }
    }
}
