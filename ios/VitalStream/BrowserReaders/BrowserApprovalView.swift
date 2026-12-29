import SwiftUI
import VitalStreamKit

/// The approval of one browser, after its QR was scanned. The screen says plainly that it approves that one browser, the
/// one whose page shows the same eight words, to read the ticked data until the date shown, and nothing else: it is not
/// a sign-in and approves no account, phone or other browser.
struct BrowserApprovalView: View {
    let offer: BrowserReaderOffer
    /// The server's request, fetched and matched to the QR: which browser asked, and when.
    let request: BrowserRequestView
    /// The server this phone is paired with, which the QR named too.
    let server: String
    /// The groups the newest manifest lists, which are the only ones offered.
    let listed: [ManifestGroupKey]
    let words: [String]
    let approve: (BrowserApprovalChoice, Date, OwnerTimeConfirmation?) async throws -> Void

    @Environment(\.dismiss) private var dismiss
    @State private var choice = BrowserApprovalChoice(groups: [])
    @State private var failure: String?
    @State private var isWorking = false
    @State private var showingSince = Date(timeIntervalSince1970: Date.now.timeIntervalSince1970.rounded(.down))
    @State private var question: TimeQuestion?
    @State private var choiceLocked = false
    @State private var finished = false

    var body: some View {
        Form {
            Section {
                Text("You are approving this one browser, the one showing these same eight words, to read the data you tick until the date shown. This is not a sign-in and approves nothing else.")
                Text(words.joined(separator: " ")).font(.body.monospaced()).textSelection(.enabled)
            }
            requestDetails
            dataChoice
            Section("Until") {
                Stepper("\(choice.days) days", value: $choice.days, in: 1 ... BrowserApprovalChoice.maxDays)
                Text("Until \(endDate.formatted(date: .complete, time: .standard))")
            }
            .disabled(isWorking || choiceLocked)
            if let failure {
                Section { Text(failure).foregroundStyle(.red) }
            }
            Section {
                if !finished {
                    Button(choiceLocked ? "Retry approval" : "Approve this browser") { Task { await submit() } }
                        .disabled(choice.groups.isEmpty || isWorking)
                }
                Button(choiceLocked ? "Close" : "Not this one", role: .cancel) { dismiss() }
                    .disabled(isWorking)
            }
        }
        .navigationTitle("Web reader")
        .onAppear { choice = .initial(listing: listed) }
        .interactiveDismissDisabled(isWorking)
        .alert(
            question.map { BrowserReadersSection.dateQuestion($0) } ?? "",
            isPresented: Binding(get: { question != nil }, set: { if !$0 { question = nil } }),
            presenting: question
        ) { asked in
            Button("Yes") { Task { await submit(BrowserReadersSection.confirm(asked)) } }
            Button("No", role: .cancel) { failure = "Check this iPhone’s date and time before retrying." }
        }
    }

    private var requestDetails: some View {
        Section {
            LabeledContent("Browser (as it says)", value: request.browser)
            LabeledContent("Asked", value: request.createdAt.formatted(date: .abbreviated, time: .standard))
            LabeledContent("Server", value: server)
            LabeledContent("Account", value: offer.accountId.uuidString.lowercased())
        } header: {
            Text("The request")
        } footer: {
            Text("A browser can call itself anything. What counts are the eight words: approve only if they match.")
        }
    }

    private var dataChoice: some View {
        Section("Data this browser may read") {
            ForEach(listed.map(\.group), id: \.self) { group in
                Toggle(isOn: binding(for: group)) {
                    Text(group.capitalized)
                    if BrowserApprovalChoice.offByDefault.contains(group) {
                        Text("Where you have been. Tick only if this browser needs it.").font(.caption)
                    }
                }
            }
        }
        .disabled(isWorking || choiceLocked)
    }

    private var endDate: Date {
        showingSince.addingTimeInterval(TimeInterval(choice.days) * 24 * 3600)
    }

    private func binding(for group: String) -> Binding<Bool> {
        Binding(
            get: { choice.groups.contains(group) },
            set: { isOn in
                if isOn { choice.groups.insert(group) } else { choice.groups.remove(group) }
            })
    }

    private func submit(_ confirmation: OwnerTimeConfirmation? = nil) async {
        isWorking = true
        choiceLocked = true
        failure = nil
        defer { isWorking = false }
        do {
            try await approve(choice, endDate, confirmation)
            dismiss()
        } catch PhoneManifestSigningError.askOwner(let asked) {
            question = asked
        } catch {
            failure = BrowserApprovalFailureText.text(for: error)
            switch error {
            case BrowserApprovalFlowError.newCode, BrowserApprovalFlowError.ended, BrowserApprovalFlowError.stopped,
                 BrowserApprovalFlowError.changedGroups, is BrowserRequestMismatch,
                 is BrowserGrantUploadRefused:
                finished = true
            default:
                break
            }
        }
    }
}
