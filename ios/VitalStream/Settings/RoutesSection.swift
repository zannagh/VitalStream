import SwiftUI
import VitalStreamKit

/// Workout routes are GPS tracks: they show where the owner was. They stay off until turned on here.
struct RoutesSection: View {
    @State private var isOn = OptInStore.groups.contains("routes")
    @State private var failure: String?

    var body: some View {
        Section {
            Toggle("Sync workout routes", isOn: $isOn)
                .onChange(of: isOn) { _, on in
                    OptInStore.set("routes", on: on)
                    if on {
                        Task { await ask() }
                    }
                }
            Text("""
                A workout route is the track of a workout, with its place and time. It is sealed on this iPhone like the \
                rest, and an API key needs its own confirmation to read it. Turning this off stops sending new routes; \
                routes already on the server stay there.
                """)
                .font(.footnote).foregroundStyle(.secondary)
            if let failure {
                Label(failure, systemImage: "exclamationmark.triangle.fill").font(.footnote).foregroundStyle(.red)
            }
        } header: {
            Label("Workout routes", systemImage: "figure.run")
        }
    }

    private func ask() async {
        do {
            try await AppServices.shared.allowNewTypes()
            failure = nil
        } catch {
            failure = "Access to Health could not be requested."
        }
    }
}
