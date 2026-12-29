import SwiftUI
import VitalStreamKit

/// The keys on this iPhone, shown while it holds the account's keys: a new recovery kit, and the move of the keys to a new
/// iPhone (scan the code the new iPhone shows, then hand over).
struct PhoneKeysSection: View {
    let record: PairingRecord

    @State private var failure: String?
    @State private var holdsKeys = false
    @State private var renewing = false
    @State private var scanningHandoff = false
    @State private var handoffOffer: PhoneHandoffOffer?

    var body: some View {
        Group {
            if holdsKeys {
                section
            }
        }
        .task { await look() }
    }

    @ViewBuilder
    private var section: some View {
        Section {
            Text("This iPhone holds the account's keys.")
            Button("Lost the recovery kit? Make a new one", systemImage: "key.viewfinder") { renewing = true }
            Button("Move the keys to a new iPhone", systemImage: "iphone.and.arrow.forward") { scanningHandoff = true }
            if let failure {
                Text(failure).foregroundStyle(.red)
            }
        } header: {
            Text("Keys on this iPhone")
        } footer: {
            Text("The server cannot read the values in records your iPhone uploads. If this iPhone is lost, another iPhone recovers the keys with the recovery kit you write down, after a 24-hour wait in which this iPhone or the web can cancel. The data is lost only if both this iPhone and the kit are gone.")
        }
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
    }

    /// Finishes a move whose reply was lost, then looks whether this iPhone holds the account's keys (it has their key
    /// file) and, if so, finishes a new kit whose answer was lost: the server's head decides both.
    private func look() async {
        guard let folder = try? PhoneKeysFolder.url() else {
            holdsKeys = false
            return
        }
        _ = try? await AppServices.shared.pairing.settleUnfinishedMove(
            record: record, slotFolder: folder, protectedDataAvailable: UIApplication.shared.isProtectedDataAvailable)
        guard let activation = try? AppServices.shared.pairing.contextGroupsActivation(record: record),
              activation.holdsKeys(slotFolder: folder)
        else {
            holdsKeys = false
            return
        }
        holdsKeys = true
        try? await AppServices.shared.pairing.kitRenewal(record: record)?.settleUnfinished(
            slotFolder: folder, protectedDataAvailable: UIApplication.shared.isProtectedDataAvailable)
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
}
