import SwiftUI
import VitalStreamKit

/// The start: scan the pairing QR code, or type the server's address.
struct ServerEntryView: View {
    @Environment(PairingStore.self) private var pairing
    @State private var address = ""
    @State private var isScanning = false

    var body: some View {
        Form {
            NoticeSection()
            Section {
                ScreenHeader(
                    symbol: "server.rack", title: "Connect to your server",
                    message: "VitalStream sends your health data, encrypted, to a server you run.")
            }
            Section {
                Button("Scan pairing QR code", systemImage: "qrcode.viewfinder") {
                    isScanning = true
                }
            } footer: {
                Text("On your server's web page, open Phones and show a pairing code.")
            }
            Section {
                TextField("https://health.example.org", text: $address)
                    .keyboardType(.URL)
                    .textContentType(.URL)
                    .textInputAutocapitalization(.never)
                    .autocorrectionDisabled()
                    .onSubmit { pairing.enterServer(address) }
                Button("Continue") {
                    pairing.enterServer(address)
                }
                .disabled(address.isEmpty)
            } header: {
                Text("Without a camera")
            } footer: {
                Text("The address of your own VitalStream server. You then sign in and enter your passphrase.")
            }
        }
        .sheet(isPresented: $isScanning) {
            ScannerSheet { code in
                isScanning = false
                pairing.scanned(code)
            }
        }
    }
}
