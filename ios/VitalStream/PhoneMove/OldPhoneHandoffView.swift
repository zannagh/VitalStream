import LocalAuthentication
import SwiftUI
import VitalStreamKit

/// The old phone's side of a move to a new iPhone: it shows the words of the new iPhone's key from its QR code, which the
/// owner compares with what the new iPhone shows; only then, after Face ID, it hands its key over. Once the new iPhone took
/// over with the recovery kit and the server unpaired this iPhone, its keys are deleted here.
struct OldPhoneHandoffView: View {
    let offer: PhoneHandoffOffer
    let sender: PhoneHandoffSender

    @Environment(PairingStore.self) private var pairing
    @Environment(\.dismiss) private var dismiss
    @State private var sent = false
    @State private var moved = false
    @State private var failure: String?
    @State private var isWorking = false

    var body: some View {
        NavigationStack {
            Form {
                if moved {
                    Section {
                        Text("The keys moved to the new iPhone and were deleted from this iPhone. It no longer reads your data.")
                        Button("Close") { dismiss() }
                    }
                } else if sent {
                    Section {
                        Text("Now finish on the new iPhone: it asks for your recovery kit and shows a new one.")
                        Button("Check", systemImage: "arrow.clockwise") { Task { await check() } }
                            .disabled(isWorking)
                    }
                } else {
                    Section {
                        Text(offer.words.joined(separator: " ")).font(.body.monospaced())
                    } header: {
                        Text("The new iPhone's words")
                    } footer: {
                        Text("The new iPhone shows words under its code. Hand over only if they are exactly these: they cover everything in the code.")
                    }
                    Section {
                        Button("They match: hand over with Face ID") { Task { await send() } }
                            .disabled(isWorking)
                        Button("Not now", role: .cancel) { dismiss() }
                    } footer: {
                        if pairing.setAside.contains(where: { $0.accountId == sender.accountId }) {
                            Text("Once the new iPhone has taken over, this iPhone deletes this account's keys, also those of a recovery you set aside here.")
                        }
                    }
                }
                if let failure {
                    Section { Text(failure).foregroundStyle(.red) }
                }
            }
            .privacyCover()
            .navigationTitle("Move to a new iPhone")
        }
    }

    private func send() async {
        failure = nil
        isWorking = true
        defer { isWorking = false }
        let owner = LAContext()
        defer { owner.invalidate() }
        guard (try? await owner.evaluatePolicy(.deviceOwnerAuthentication, localizedReason: "Hand the keys to the new iPhone")) == true
        else { return }
        do {
            try await sender.send(
                offer, slotFolder: try PhoneKeysFolder.url(), protectedDataAvailable: UIApplication.shared.isProtectedDataAvailable,
                owner: owner)
            sent = true
        } catch BrowserReaderOfferError.otherAccount {
            failure = "This code is for another account."
        } catch {
            failure = "The keys were not handed over. Is the new iPhone set up to recover this account? Try again."
        }
    }

    private func check() async {
        isWorking = true
        defer { isWorking = false }
        moved = (try? await sender.settle(
            slotFolder: try PhoneKeysFolder.url(), protectedDataAvailable: UIApplication.shared.isProtectedDataAvailable)) ?? false
        if !moved {
            failure = "The new iPhone has not taken over yet."
        }
    }
}
