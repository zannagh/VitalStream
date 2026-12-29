import SwiftUI
import VitalStreamKit

struct BrowserReadersSection: View {
    let record: PairingRecord
    @Binding var readers: [BrowserReaderListing]?

    @State private var flow: BrowserApprovalFlow?
    @State private var canApprove = false
    @State private var pending = false
    @State private var scanning = false
    @State private var proposal: BrowserApprovalProposal?
    @State private var failure: String?
    @State private var working = false
    @State private var stopReader: BrowserReaderListing?
    @State private var question: TimeQuestion?
    @State private var questionReader: UUID?

    var body: some View {
        section
        .task { refreshAvailability() }
        .sheet(isPresented: $scanning, onDismiss: openApproval) {
            ScannerSheet(purpose: .browserApproval, onCode: scanned)
        }
        .sheet(item: $proposal, onDismiss: { Task { await load() } }) { proposal in
            NavigationStack {
                BrowserApprovalView(
                    offer: proposal.offer, request: proposal.request, server: record.server.origin, listed: proposal.listed, words: proposal.words
                ) {
                    choice, expiry, confirmation in
                    try await approve(proposal, choice: choice, expiresAt: expiry, confirmation: confirmation)
                }
                .privacyCover()
            }
        }
        .confirmationDialog(
            "Remove this web reader?",
            isPresented: Binding(get: { stopReader != nil }, set: { if !$0 { stopReader = nil } }),
            presenting: stopReader
        ) { reader in
            Button("Remove reader", role: .destructive) { Task { await run(reader.id) } }
        }
        .alert(
            question.map { Self.dateQuestion($0) } ?? "",
            isPresented: Binding(get: { question != nil }, set: { if !$0 { question = nil } }),
            presenting: question
        ) { asked in
            Button("Yes") {
                let id = questionReader
                Task { await run(id, confirmation: Self.confirm(asked)) }
            }
            Button("No", role: .cancel) { failure = "Check this iPhone’s date and time before retrying." }
        }
    }

    @ViewBuilder
    private var section: some View {
        if let readers {
            Section {
                ForEach(readers) { row($0) }
                if pending {
                    Button("Retry browser approval") { Task { await run() } }
                        .disabled(!canApprove || working)
                }
                Button("Approve a browser…") { scanning = true }
                    .disabled(!canApprove || pending || working)
                if !canApprove {
                    Text(Self.failureText(BrowserApprovalFlowError.noKeys)).font(.caption)
                }
                if let failure { Text(failure).foregroundStyle(.red) }
                NavigationLink("API keys and webhooks") {
                    Form { CredentialApprovalSection(record: record, showsEmptyState: true) }
                        .privacyCover()
                        .navigationTitle("API keys and webhooks")
                }
            } header: {
                Text("Web readers")
            } footer: {
                Text("A web reader is one browser you approved with this phone. It reads only what you ticked, until its date.")
            }
        }
    }

    @State private var scannedCode: String?

    private func scanned(_ text: String) {
        scannedCode = text
        scanning = false
    }

    private func openApproval() {
        guard let scannedCode else { return }
        self.scannedCode = nil
        Task { await check(scannedCode) }
    }

    private func check(_ text: String) async {
        working = true
        failure = nil
        defer { working = false }
        do {
            guard let flow else { throw BrowserApprovalFlowError.noKeys }
            proposal = try await flow.proposal(
                text, slotFolder: PhoneKeysFolder.url(), protectedDataAvailable: UIApplication.shared.isProtectedDataAvailable)
        } catch {
            failure = Self.failureText(error)
        }
    }

    private func approve(
        _ proposal: BrowserApprovalProposal, choice: BrowserApprovalChoice, expiresAt: Date, confirmation: OwnerTimeConfirmation?
    ) async throws {
        guard let flow else { throw BrowserApprovalFlowError.noKeys }
        let folder = try PhoneKeysFolder.url()
        let available = UIApplication.shared.isProtectedDataAvailable
        if try flow.hasPending(slotFolder: folder) {
            try await flow.retry(
                slotFolder: folder, protectedDataAvailable: available, requestId: proposal.id, timeConfirmation: confirmation)
        } else {
            try await flow.approve(
                proposal, choice: choice, expiresAt: expiresAt, slotFolder: folder, protectedDataAvailable: available,
                timeConfirmation: confirmation)
        }
    }

    private func run(_ stop: UUID? = nil, confirmation: OwnerTimeConfirmation? = nil) async {
        guard !working, let flow else { return }
        working = true
        failure = nil
        defer { working = false }
        do {
            let folder = try PhoneKeysFolder.url()
            let available = UIApplication.shared.isProtectedDataAvailable
            if let stop {
                try await flow.stop(stop, slotFolder: folder, protectedDataAvailable: available, timeConfirmation: confirmation)
            } else {
                try await flow.retry(slotFolder: folder, protectedDataAvailable: available, timeConfirmation: confirmation)
            }
        } catch PhoneManifestSigningError.askOwner(let asked) {
            (question, questionReader) = (asked, stop)
        } catch {
            failure = Self.failureText(error)
        }
        await load()
    }

    private func load() async {
        refreshAvailability()
        do {
            readers = try await BrowserReaderClient(device: AppServices.shared.pairing.deviceSession).list()
        } catch {
            if failure == nil { failure = "Could not load web readers. Try again when the server is reachable." }
        }
    }

    private func refreshAvailability() {
        let pairing = AppServices.shared.pairing
        let found = try? pairing.browserApproval(record: record)
        let folder = try? PhoneKeysFolder.url()
        flow = found
        canApprove = folder.map { found?.holdsKeys(slotFolder: $0) == true } ?? false
        pending = folder.flatMap { try? found?.hasPending(slotFolder: $0) } ?? false
    }

    private func row(_ reader: BrowserReaderListing) -> some View {
        let state = reader.state(at: .now)
        return VStack(alignment: .leading) {
            Text(reader.groups.joined(separator: ", "))
            Text(Self.state(state, until: reader.expiresAt)).font(.caption)
            if canApprove {
                Button(state == .stoppedFromWeb ? "Confirm removal" : "Remove reader", role: .destructive) {
                    stopReader = reader
                }
                .buttonStyle(.borderless)
                .disabled(working)
            }
        }
    }

    static func state(_ state: BrowserReaderListing.State, until date: Date) -> String {
        switch state {
        case .reading: "Reads until \(date.formatted(date: .abbreviated, time: .omitted))"
        case .endingSoon: "Ends \(date.formatted(date: .abbreviated, time: .omitted)); approve it again to keep it"
        case .expired: "Ended; remove it, or approve the browser again"
        case .stoppedFromWeb: "Stopped from the web. Confirm its removal."
        }
    }

    static func dateQuestion(_ question: TimeQuestion) -> String {
        let date = Date(timeIntervalSince1970: Double(question.datedAtMs) / 1000)
        return "Is it \(date.formatted(date: .complete, time: .shortened))?"
    }

    static func confirm(_ question: TimeQuestion) -> OwnerTimeConfirmation {
        question.answered(atMs: Int64(Date.now.timeIntervalSince1970 * 1000))
    }

    static func failureText(_ error: Error) -> String {
        switch error {
        case BrowserReaderOfferError.otherServer: "This browser is signed in to another server."
        case BrowserReaderOfferError.otherAccount: "This browser is signed in to another account."
        case is BrowserReaderOfferError: "This is not a browser’s approval code."
        case BrowserApprovalFlowError.noKeys: "This phone does not hold this account’s keys, so it cannot approve a browser."
        case BrowserRequestMismatch.notFound, BrowserApprovalFlowError.newCode: "Start a new approval in the browser and scan its new code."
        case BrowserRequestMismatch.notPending: "This request was approved or has ended. Start again in the browser."
        case is BrowserRequestMismatch: "The server’s request does not match this code. Start again in the browser."
        case is BrowserApprovalNotAuthenticated: "This action needs Face ID, Touch ID or your passcode."
        case BrowserApprovalFlowError.ended: "This approval has ended. Start again in the browser."
        case BrowserApprovalFlowError.stopped: "This browser was already stopped."
        case BrowserApprovalFlowError.changedGroups: "The phone’s keys changed. Scan the code again to review the available groups."
        case BrowserApprovalFlowError.unconfirmed, BrowserApprovalFlowError.pending: "The approval is waiting for confirmation. Try again."
        default: "The request did not go through. Try again."
        }
    }
}
