import LocalAuthentication
import SwiftUI
import VitalStreamKit

/// API keys and webhooks that wait for this phone after the move or a key change. Each shows its key's eight words, to
/// compare with what the client tool prints; approving asks for Face ID, which opens the keys, and signs a grant for that
/// one key. Shown only while the server lists something to approve.
struct CredentialApprovalSection: View {
    let record: PairingRecord

    @State private var entries: [CredentialForPhone] = []
    @State private var question: (CredentialForPhone, TimeQuestion)?
    @State private var failure: String?
    @State private var working: UUID?

    var body: some View {
        Group {
            if !entries.isEmpty {
                Section {
                    ForEach(entries) { entry in
                        CredentialApprovalRow(entry: entry, isWorking: working == entry.id) {
                            Task { await approve(entry, nil) }
                        }
                    }
                    if let failure {
                        Text(failure).foregroundStyle(.red)
                    }
                } header: {
                    Text("API keys and webhooks")
                } footer: {
                    Text("Approve only a key whose eight words match the ones the client tool shows. Each approval lets that one key read the groups listed. A webhook that waits more than 7 days stops for good.")
                }
            }
        }
        .task { await load() }
        .alert(
            question.map { "Is it \(Self.date($0.1))?" } ?? "",
            isPresented: Binding(get: { question != nil }, set: { if !$0 { question = nil } })
        ) {
            Button("Yes") { answer() }
            Button("No", role: .cancel) { failure = "Set this iPhone's date and time, then try again." }
        } message: {
            Text("The approval is signed with this date.")
        }
    }

    private func load() async {
        entries = (try? await reapproval()?.list().filter(\.isWaiting)) ?? []
    }

    private func answer() {
        guard let (entry, asked) = question else { return }
        question = nil
        Task { await approve(entry, asked.answered(atMs: Int64(Date().timeIntervalSince1970 * 1000))) }
    }

    private func approve(_ entry: CredentialForPhone, _ confirmation: OwnerTimeConfirmation?) async {
        failure = nil
        working = entry.id
        defer { working = nil }
        let owner = LAContext()
        guard (try? await owner.evaluatePolicy(.deviceOwnerAuthentication, localizedReason: "Approve \(entry.name) to read your data")) == true,
              let flow = try? reapproval()
        else {
            return
        }
        do {
            try await flow.approve(
                entry, slotFolder: try PhoneMoveView.folder(), protectedDataAvailable: UIApplication.shared.isProtectedDataAvailable,
                owner: owner, timeConfirmation: confirmation)
            await load()
        } catch PhoneManifestSigningError.askOwner(let asked) {
            question = (entry, asked)
        } catch CredentialReapprovalError.groupNotListed {
            failure = "This key reads a group this iPhone's keys do not list. Make the key again later."
        } catch {
            failure = "The approval did not go through. Try again."
        }
    }

    private func reapproval() throws -> CredentialReapproval? {
        try AppServices.shared.pairing.credentialReapproval(record: record)
    }

    private static func date(_ question: TimeQuestion) -> String {
        Date(timeIntervalSince1970: Double(question.datedAtMs) / 1000).formatted(date: .complete, time: .shortened)
    }
}
