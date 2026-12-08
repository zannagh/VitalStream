import SwiftUI
import VitalStreamKit

/// The entry under Location detail that opens the location diagnostics, with today's minutes on it so it is seen.
struct LocationDiagnosticsRow: View {
    var body: some View {
        NavigationLink {
            LocationDiagnosticsView()
        } label: {
            LabeledContent {
                Text("\(AppServices.shared.context.locationMinutesToday) min today")
            } label: {
                Label("Location recording diagnostics", systemImage: "stethoscope")
            }
        }
    }
}
