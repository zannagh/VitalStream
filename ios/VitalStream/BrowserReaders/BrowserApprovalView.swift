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
    let approve: (BrowserApprovalChoice) async throws -> Void

    @Environment(\.dismiss) private var dismiss
    @State private var choice = BrowserApprovalChoice(groups: [])
    @State private var failure: String?
    @State private var isWorking = false

    var body: some View {
        Form {
            Section {
                Text("You are approving this one browser").font(.title2.bold())
                Text("Approve only if the browser in front of you shows exactly these eight words. It may then read the data you tick below, until the date below. This is not a sign-in and approves nothing else.")
                Text(words).font(.body.monospaced()).textSelection(.enabled)
            }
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
            Section("Until") {
                Stepper("\(choice.days) days", value: $choice.days, in: 1 ... BrowserApprovalChoice.maxDays)
                Text("Until \(endDate.formatted(date: .complete, time: .omitted))")
            }
            if let failure {
                Section { Text(failure).foregroundStyle(.red) }
            }
            Section {
                Button("Approve this browser") { Task { await submit() } }
                    .disabled(choice.groups.isEmpty || isWorking)
                Button("Not this one", role: .cancel) { dismiss() }
            }
        }
        .navigationTitle("Web reader")
        .onAppear { choice = .initial(listing: listed) }
    }

    // Until signing exists this is the date the chosen days reach; the signer will show the grant's own end instead.
    private var endDate: Date {
        Date.now.addingTimeInterval(TimeInterval(choice.days) * 24 * 3600)
    }

    private var words: String {
        (try? offer.words().joined(separator: " ")) ?? "—"
    }

    private func binding(for group: String) -> Binding<Bool> {
        Binding(
            get: { choice.groups.contains(group) },
            set: { isOn in if isOn { choice.groups.insert(group) } else { choice.groups.remove(group) } })
    }

    private func submit() async {
        isWorking = true
        defer { isWorking = false }
        do {
            try await approve(choice)
            dismiss()
        } catch {
            failure = BrowserReadersSection.text(for: error)
        }
    }
}
