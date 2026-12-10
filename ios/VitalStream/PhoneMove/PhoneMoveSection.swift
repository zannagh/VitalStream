import SwiftUI
import VitalStreamKit

/// The way into the move to phone keys: scan the code the web page shows, then Face ID, then the phone checks the server's
/// keys before it shows anything to confirm. Shown while the phone asks the server whether the account may move (its
/// allowlist), and kept when the answer could not be had (a busy server during an upload, no network), with a retry;
/// hidden only when the server says no. The ask queues behind the request the sync has in flight, so it can take a while.
struct PhoneMoveSection: View {
    let record: PairingRecord

    @State private var scanning = false
    @State private var prepared: PhoneMovePrepared?
    @State private var failure: String?
    @State private var isWorking = false
    @State private var availability = Availability.checking
    @State private var isSettled = false
    @State private var renewing = false
    @State private var scanningHandoff = false
    @State private var handoffOffer: PhoneHandoffOffer?

    var body: some View {
        Group {
            if isSettled || availability != .notAllowed {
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
                switch availability {
                case .checking:
                    ProgressView("Checking whether this account may move its keys…")
                case .unknown:
                    Text("The server could not be asked whether this account may move its keys. It may be busy while a large upload runs.")
                        .font(.footnote)
                    Button("Ask again", systemImage: "arrow.clockwise") { Task { await look() } }
                case .allowed, .notAllowed:
                    Button("Move the keys to this phone", systemImage: "key") { scanning = true }
                        .disabled(isWorking)
                }
            }
            if isWorking {
                ProgressView("Checking the server's keys")
            }
            if let failure {
                Text(failure).foregroundStyle(.red)
            }
        } header: {
            Text("Keys on this iPhone")
        } footer: {
            Text("Moves this account's keys from the server to this iPhone. Afterwards the server cannot open your data, and syncing goes on under this iPhone's keys. If this iPhone is lost, another iPhone recovers the keys with the recovery kit you write down, after a 24-hour wait in which this iPhone or the web can cancel. The data is lost only if both this iPhone and the kit are gone.")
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

    /// Finishes a move whose reply was lost, else asks the server whether this account may move. A settled move (also one
    /// just finished in the sheet) hides the button for good: the server serves no manifest to move from. A question that
    /// got no answer is not taken for a no: the section says so and offers to ask again.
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
        availability = .checking
        do {
            availability = try await flow.isAllowed() ? .allowed : .notAllowed
        } catch {
            // Leaving the screen cancels the question; it is asked again when the screen shows.
            availability = Task.isCancelled ? .checking : .unknown
        }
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

/// What the phone knows about whether the server lets this account move its keys.
private enum Availability {
    case checking
    case allowed
    case notAllowed
    /// No answer: a busy server, no network, a time-out.
    case unknown
}
