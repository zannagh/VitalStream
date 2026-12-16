import AVFoundation
import SwiftUI

/// The camera, asked for only when the person chooses to scan.
struct ScannerSheet: View {
    let onCode: (String) -> Void

    @Environment(\.dismiss) private var dismiss
    @State private var isAllowed: Bool?

    var body: some View {
        NavigationStack {
            content
                .navigationTitle("Scan setup or recovery code")
                .navigationBarTitleDisplayMode(.inline)
                .toolbar {
                    Button("Cancel") { dismiss() }
                }
        }
        .task {
            isAllowed = await AVCaptureDevice.requestAccess(for: .video)
        }
    }

    @ViewBuilder
    private var content: some View {
        switch isAllowed {
        case .none:
            ProgressView()
        case .some(true):
            QRScannerView(onCode: onCode)
                .ignoresSafeArea(edges: .bottom)
        case .some(false):
            Text("Allow the camera in Settings to scan, or type the server's address instead.")
                .multilineTextAlignment(.center)
                .padding()
        }
    }
}
