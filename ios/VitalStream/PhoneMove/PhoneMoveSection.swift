import SwiftUI
import VitalStreamKit

/// The way into the move to phone keys: scan the code the web page shows, then Face ID, then the phone checks the server's
/// keys before it shows anything to confirm. Shown only when the server lets the account move (its allowlist of synthetic
/// test accounts): afterwards the app stops syncing until sync works with phone-held keys, and a lost Secure Enclave key
/// loses the data until the recovery flow exists.
struct PhoneMoveSection: View {
    let record: PairingRecord

    @State private var scanning = false
    @State private var prepared: PhoneMovePrepared?
    @State private var failure: String?
    @State private var isWorking = false
    @State private var isAllowed = false
    @State private var isSettled = false
    @State private var renewing = false
    @State private var scanningHandoff = false
    @State private var handoffOffer: PhoneHandoffOffer?

    var body: some View {
        Group {
            if isAllowed || isSettled {
                section
            }
        }
        .task { await look() }
    }

    @ViewBuilder
    private var section: some View {
        Section {
            if isSettled {
                Text("This iPhone holds the account's keys now.")
                Button("Lost the recovery kit? Make a new one", systemImage: "key.viewfinder") { renewing = true }
                Button("Move the keys to a new iPhone", systemImage: "iphone.and.arrow.forward") { scanningHandoff = true }
            } else {
                Button("Move the keys to this phone", systemImage: "key") { scanning = true }
                    .disabled(isWorking)
            }
            if isWorking {
                ProgressView("Checking the server's keys")
            }
            if let failure {
                Text(failure).foregroundStyle(.red)
            }
        } header: {
            Text("Test accounts only")
        } footer: {
            Text("Moves this account's keys from the server to this iPhone. Afterwards the server cannot open your data, and this app stops syncing until it works with keys on the phone. If this iPhone is lost, another iPhone recovers the keys with the recovery kit you write down; without the kit the data is lost. Only for synthetic test accounts.")
        }
        .sheet(isPresented: $scanning) { ScannerSheet(onCode: scanned) }
        .sheet(isPresented: $scanningHandoff) { ScannerSheet(onCode: scannedHandoff) }
        .sheet(item: Binding(get: { handoffOffer.map(HandoffSheet.init) }, set: { handoffOffer = $0?.offer })) { sheet in
            if let sender = try? AppServices.shared.pairing.phoneHandoffSender(record: record) {
                OldPhoneHandoffView(offer: sheet.offer, sender: sender)
            }
        }
        .sheet(isPresented: $renewing) {
            if let renewal = try? AppServices.shared.pairing.kitRenewal(record: record) {
                NewKitView(renewal: renewal)
            }
        }
        .sheet(
            isPresented: Binding(get: { prepared != nil }, set: { if !$0 { prepared = nil } }),
            onDismiss: { Task { await look() } }
        ) {
            if let prepared {
                PhoneMoveView(prepared: prepared, flow: AppServices.shared.pairing.phoneMoveFlow(record: record))
            }
        }
    }

    /// Finishes a move whose reply was lost, else asks the server whether this account may move. Fails closed. A settled
    /// move (also one just finished in the sheet) hides the button for good: the server serves no manifest to move from.
    private func look() async {
        let flow = AppServices.shared.pairing.phoneMoveFlow(record: record)
        if let folder = try? PhoneMoveView.folder(),
           (try? await flow.settleUnfinished(
               slotFolder: folder, protectedDataAvailable: UIApplication.shared.isProtectedDataAvailable)) == true {
            isSettled = true
            // A new kit whose answer was lost: the server's head decides it.
            try? await AppServices.shared.pairing.kitRenewal(record: record)?.settleUnfinished(
                slotFolder: folder, protectedDataAvailable: UIApplication.shared.isProtectedDataAvailable)
            return
        }
        isAllowed = (try? await flow.isAllowed()) ?? false
    }

    private func scannedHandoff(_ text: String) {
        scanningHandoff = false
        failure = nil
        do {
            let offer = try PhoneHandoffOffer(parsing: text)
            guard let sender = try AppServices.shared.pairing.phoneHandoffSender(record: record) else {
                failure = "This iPhone holds no keys to hand over."
                return
            }
            try offer.requireFor(server: record.server.origin, account: sender.accountId)
            handoffOffer = offer
        } catch BrowserReaderOfferError.otherServer {
            failure = "This code is for another server."
        } catch BrowserReaderOfferError.otherAccount {
            failure = "This code is for another account."
        } catch {
            failure = "This is not a code from a new iPhone setting up this account."
        }
    }

    private func scanned(_ text: String) {
        scanning = false
        Task { await prepare(text) }
    }

    private func prepare(_ text: String) async {
        failure = nil
        isWorking = true
        defer { isWorking = false }
        do {
            let offer = try PhoneMoveOffer(parsing: text)
            guard await SystemOwnerAuthenticator().authenticate(reason: "Move this account's keys to this iPhone") else {
                return
            }
            prepared = try await AppServices.shared.pairing.phoneMoveFlow(record: record).prepare(offer)
        } catch {
            failure = Self.text(for: error)
        }
    }

    static func text(for error: Error) -> String {
        switch error {
        case BrowserReaderOfferError.malformed: "This is not a move code from the VitalStream web page."
        case BrowserReaderOfferError.otherServer: "This move code is for another server."
        case BrowserReaderOfferError.otherAccount: "This move code is for another account."
        case PhoneMoveRefusal.notAllowed: "This server does not let this account move its keys."
        case PhoneMoveRefusal.testReadFailed(let group, let epoch):
            "Stored \(group) data (key version \(epoch)) does not open with the keys the server sent. Nothing was changed."
        default: "The move could not start. Show a new code on the web page and try again."
        }
    }
}
