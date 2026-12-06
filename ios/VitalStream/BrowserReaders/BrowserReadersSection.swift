import SwiftUI
import VitalStreamKit

/// Browsers that may read this account's data, for accounts whose phone holds the keys only: the server answers 404 for
/// every other account, and then this section shows nothing at all. Lists each reader with what the owner should do,
/// and scans a browser's approval code.
struct BrowserReadersSection: View {
    let serverOrigin: String
    /// The phone's keys for this account; nil until the account moved to phone keys, and then nothing can be approved.
    let keys: (any BrowserApprovalKeys)?

    @State private var readers: [BrowserReaderListing]?
    @State private var scanning = false
    @State private var offer: BrowserReaderOffer?
    @State private var scanFailure: String?

    var body: some View {
        if let readers {
            Section {
                ForEach(readers) { row($0) }
                Button("Approve a browser…") { scanning = true }
                    .disabled(keys == nil)
                if keys == nil { Text(Self.text(for: BrowserApprovalUnavailable())).font(.caption) }
                if let scanFailure { Text(scanFailure).foregroundStyle(.red) }
            } header: {
                Text("Web readers")
            } footer: {
                Text("A web reader is one browser you approved with this phone. It reads only what you ticked, until its date.")
            }
            .sheet(isPresented: $scanning) { ScannerSheet(onCode: scanned) }
            .sheet(item: $offer) { offer in
                NavigationStack { BrowserApprovalView(offer: offer, listed: keys?.listed ?? [], approve: Self.approve) }
            }
        } else {
            EmptyView().task { readers = try? await Self.client.list() }
        }
    }

    private static var client: BrowserReaderClient {
        BrowserReaderClient(device: AppServices.shared.pairing.deviceSession)
    }

    @ViewBuilder
    private func row(_ reader: BrowserReaderListing) -> some View {
        VStack(alignment: .leading) {
            Text(reader.groups.joined(separator: ", "))
            Text(Self.state(reader.state(at: .now), until: reader.expiresAt)).font(.caption)
        }
    }

    private func scanned(_ text: String) {
        scanning = false
        do {
            guard let keys else { throw BrowserApprovalUnavailable() }
            let parsed = try BrowserReaderOffer(parsing: text)
            try parsed.requireFor(server: serverOrigin, account: keys.accountId)
            (offer, scanFailure) = (parsed, nil)
        } catch {
            scanFailure = Self.text(for: error)
        }
    }

    /// Approving needs the account's keys on this phone, which the move to phone keys brings, and, before signing, the
    /// checks docs/web-reading.md requires (the request fetched and matched, the screen's details, Face ID first).
    private static func approve(_ choice: BrowserApprovalChoice) async throws {
        throw BrowserApprovalUnavailable()
    }

    static func state(_ state: BrowserReaderListing.State, until date: Date) -> String {
        switch state {
        case .reading: "Reads until \(date.formatted(date: .abbreviated, time: .omitted))"
        case .endingSoon: "Ends \(date.formatted(date: .abbreviated, time: .omitted)); approve it again to keep it"
        case .expired: "Ended; remove it, or approve the browser again"
        case .stoppedFromWeb: "Stopped from the web; confirm its removal"
        }
    }

    static func text(for error: Error) -> String {
        switch error {
        case BrowserReaderOfferError.otherServer: "This browser is signed in to another server."
        case BrowserReaderOfferError.otherAccount: "This browser is signed in to another account."
        case is BrowserReaderOfferError: "This is not a browser's approval code."
        case is BrowserApprovalUnavailable: "This phone does not hold this account's keys yet, so it cannot approve a browser."
        default: "The approval did not go through. Try again."
        }
    }
}

/// The phone cannot approve yet: it does not hold the account's keys.
struct BrowserApprovalUnavailable: Error {}

extension BrowserReaderOffer: @retroactive Identifiable {
    public var id: UUID { requestId }
}
