import SwiftUI
import VitalStreamKit

/// The first screen: the server (the default one, or the person's own), creating an account there, scanning the setup,
/// pairing or recovery code from its web page, or the demo.
struct ServerEntryView: View {
    @Environment(PairingStore.self) private var pairing
    /// Opens the demo on made-up data.
    let onDemo: () -> Void

    @State private var showsScanner = false

    private var choice: ServerChoice {
        AppServices.shared.serverChoice
    }

    var body: some View {
        Form {
            NoticeSection()
            Section {
                ScreenHeader(
                    symbol: "server.rack", title: "Connect to your server",
                    message: "VitalStream sends your health data, encrypted, to a VitalStream server.")
            }
            ServerChoiceSection(choice: choice)
            scanSection
            CreateAccountSection(choice: choice)
            recoverySection
            SetAsideSection(canContinue: true)
            Section {
                Button("Try with sample data", systemImage: "play.circle", action: onDemo)
            } footer: {
                Text("Explore the app with made-up data. Nothing is sent to a server and nothing is kept.")
            }
        }
        .sheet(isPresented: $showsScanner) {
            ScannerSheet { code in
                showsScanner = false
                // A code names its own server; the chosen one is only compared with it.
                pairing.scanned(code, chosen: choice.server)
            }
        }
    }

    private var scanSection: some View {
        Section {
            Button("Scan setup or recovery QR code", systemImage: "qrcode.viewfinder") { showsScanner = true }
        } footer: {
            Text("A new account's setup page shows a setup code. For a new iPhone of an account that is set up, open "
                + "Security, Recover on a new iPhone on the web page.")
        }
    }

    private var recoverySection: some View {
        Section {
            Button("Scan the recovery QR code", systemImage: "arrow.triangle.2.circlepath") { showsScanner = true }
        } header: {
            Text("Lost the iPhone that holds your keys, or moving to a new one?")
        } footer: {
            Text("On the server's web page, open Security, then Recover on a new iPhone, and scan its code. This iPhone "
                + "becomes the account's recovery device. You need the recovery kit you wrote down.")
        }
    }
}
