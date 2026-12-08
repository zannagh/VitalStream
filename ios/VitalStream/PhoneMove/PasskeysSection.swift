import LocalAuthentication
import SwiftUI
import VitalStreamKit

/// The account's passkeys, while this iPhone holds its keys: the phone decides about them, so a stolen passkey cannot
/// remove the owner's. Removing one asks for Face ID and ends its sessions on the server. Shown only when the server lists
/// passkeys to this phone.
struct PasskeysSection: View {
    let record: PairingRecord

    @State private var passkeys: [PhonePasskey] = []
    @State private var failure: String?
    @State private var isWorking = false

    var body: some View {
        Group {
            if !passkeys.isEmpty {
                Section {
                    ForEach(passkeys) { passkey in
                        HStack {
                            VStack(alignment: .leading) {
                                Text(passkey.added?.formatted(date: .abbreviated, time: .shortened) ?? "Added")
                                Text(passkey.hint).font(.caption.monospaced()).foregroundStyle(.secondary)
                            }
                            Spacer()
                            Button("Remove", role: .destructive) { Task { await remove(passkey) } }
                                .disabled(isWorking || passkeys.count < 2)
                        }
                    }
                    if let failure {
                        Text(failure).foregroundStyle(.red)
                    }
                } header: {
                    Text("Passkeys")
                } footer: {
                    Text("Remove a passkey you do not know, or one that was stolen; it then signs nobody in. The last passkey stays: add another one on the web page first.")
                }
            }
        }
        .task { await load() }
    }

    private func load() async {
        passkeys = (try? await AppServices.shared.pairing.passkeyControl(record: record)?.control.list()) ?? []
    }

    private func remove(_ passkey: PhonePasskey) async {
        failure = nil
        isWorking = true
        defer { isWorking = false }
        let owner = LAContext()
        defer { owner.invalidate() }
        guard (try? await owner.evaluatePolicy(.deviceOwnerAuthentication, localizedReason: "Remove this passkey")) == true
        else { return }
        do {
            guard let found = try AppServices.shared.pairing.passkeyControl(record: record) else {
                return
            }
            try await found.control.remove(
                passkey.id, userId: found.userId, slotFolder: try PhoneMoveView.folder(),
                protectedDataAvailable: UIApplication.shared.isProtectedDataAvailable, owner: owner)
        } catch PasskeyControlError.lastOne {
            failure = "This is the last passkey. Add another one on the web page first."
        } catch PasskeyControlError.notFound {
            failure = nil
        } catch {
            failure = "The passkey could not be removed. Try again."
        }
        await load()
    }
}
