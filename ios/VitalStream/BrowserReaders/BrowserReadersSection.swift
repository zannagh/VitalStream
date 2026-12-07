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
    /// The server's request for `offer`, fetched and matched to the QR before the approval screen opens.
    @State private var request: BrowserRequestView?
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
                if let request {
                    NavigationStack {
                        BrowserApprovalView(
                            offer: offer, request: request, server: serverOrigin, listed: keys?.listed ?? [],
                            approve: { [keys] choice in try await Self.approve(offer, choice, keys: keys) })
                    }
                }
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
        Task { await check(text) }
    }

    /// The QR read, then the request fetched from the server and matched to it: only then is it shown as approvable.
    private func check(_ text: String) async {
        do {
            guard let keys else { throw BrowserApprovalUnavailable() }
            let parsed = try BrowserReaderOffer(parsing: text)
            try parsed.requireFor(server: serverOrigin, account: keys.accountId)
            let matched = try await Self.gate().check(parsed)
            (request, offer, scanFailure) = (matched, parsed, nil)
        } catch {
            scanFailure = Self.text(for: error)
        }
    }

    private static func gate() -> BrowserApprovalGate {
        let client = client
        return BrowserApprovalGate(fetch: { try await client.request($0) }, owner: SystemOwnerAuthenticator())
    }

    /// Signs, wraps and sends an approval; nil until the move to phone keys brings this phone the account's keys.
    private static let signer: (@Sendable (BrowserReaderOffer, BrowserApprovalChoice) async throws -> Void)? = nil

    /// While there is no signer, refused before the gate, so no Face ID is asked for nothing. Then: the request checked
    /// again and the owner authenticated right before the signer signs, wraps and sends.
    private static func approve(_ offer: BrowserReaderOffer, _ choice: BrowserApprovalChoice, keys: (any BrowserApprovalKeys)?) async throws {
        guard keys != nil, let signer else { throw BrowserApprovalUnavailable() }
        try await gate().approve(offer) { try await signer(offer, choice) }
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
        case BrowserRequestMismatch.notFound: "The server knows no such request. Start again in the browser."
        case BrowserRequestMismatch.notPending: "This request no longer waits: it was approved or has ended. Start again in the browser."
        case is BrowserRequestMismatch: "The server's request does not match this code. Do not approve it; start again in the browser."
        case is BrowserApprovalNotAuthenticated: "Approving needs Face ID, Touch ID or your passcode. Nothing was approved."
        default: "The approval did not go through. Try again."
        }
    }
}

/// The phone cannot approve yet: it does not hold the account's keys.
struct BrowserApprovalUnavailable: Error {}

extension BrowserReaderOffer: @retroactive Identifiable {
    public var id: UUID { requestId }
}
