import SwiftUI
import VitalStreamKit

/// The first screen: scan the pairing code from the server's web page, type the server's address, or try the demo.
struct ServerEntryView: View {
    @Environment(PairingStore.self) private var pairing
    /// Opens the demo on made-up data.
    let onDemo: () -> Void

    @State private var address = ""
    @State private var showsScanner = false

    var body: some View {
        Form {
            NoticeSection()
            Section {
                ScreenHeader(
                    symbol: "server.rack", title: "Connect to your server",
                    message: "VitalStream sends your health data, encrypted, to a server you run.")
            }
            scanSection
            typedSection
            Section {
                Button("Try the demo", systemImage: "play.circle", action: onDemo)
            } footer: {
                Text("Explore the app with made-up data. No server or Health access is used.")
            }
        }
        .sheet(isPresented: $showsScanner) {
            ScannerSheet { code in
                showsScanner = false
                // A setup code names its own server; the typed address, if any, is only compared with it.
                pairing.scanned(code, chosen: ServerAddress(address))
            }
        }
    }

    private var scanSection: some View {
        Section {
            Button("Scan setup or pairing QR code", systemImage: "qrcode.viewfinder") { showsScanner = true }
        } footer: {
            Text("A new account's setup page shows a setup code. For an account that is set up, open Phones on the web "
                + "page and show a pairing code.")
        }
    }

    private var typedSection: some View {
        Section {
            TextField("https://health.example.org", text: $address)
                .keyboardType(.URL)
                .textContentType(.URL)
                .textInputAutocapitalization(.never)
                .autocorrectionDisabled()
                .onSubmit(submit)
            Button("Continue", action: submit)
                .disabled(address.isEmpty)
        } header: {
            Text("Without a camera")
        } footer: {
            Text("The address of your own VitalStream server. You then sign in and enter your passphrase.")
        }
    }

    private func submit() {
        pairing.enterServer(address)
    }
}
