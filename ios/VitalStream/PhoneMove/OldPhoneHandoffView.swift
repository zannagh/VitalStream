import LocalAuthentication
import SwiftUI
import VitalStreamKit

/// The old phone's side of a move to a new iPhone: it shows the words of the new iPhone's key from its QR code, which the
/// owner compares with what the new iPhone shows; only then, after Face ID, it hands its key over. Once the
/// server signs this iPhone out after that, its keys are deleted here, whether the new iPhone took over or the web unpaired it.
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
                        Text("The server signed this iPhone out, and this account's keys were deleted from it. It no longer reads your data.")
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
                            Text("When the server signs this iPhone out after you hand over, this iPhone deletes this account's keys, also those of a recovery you set aside here.")
                        } else {
                            Text("When the server signs this iPhone out after you hand over, this iPhone deletes this account's keys.")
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
        } catch PhoneSendFailure.mayHaveArrived {
            failure = "No answer came. The keys may have been handed over: look whether the new iPhone goes on. If not, try again."
            if let folder = try? PhoneKeysFolder.url(), sender.keepsKeys(slotFolder: folder) {
                failure? += " This iPhone keeps its keys."
            }
        } catch PhoneHandoffError.notNoted {
            sent = true
            failure = "The keys were handed over, but this iPhone could not note it. It keeps its keys, also after the server signs it out."
        } catch {
            failure = "The keys were not handed over. Is the new iPhone set up to recover this account? Try again."
        }
    }

    private func check() async {
        isWorking = true
        defer { isWorking = false }
        failure = nil
        do {
            moved = try await sender.settle(
                slotFolder: try PhoneKeysFolder.url(), protectedDataAvailable: UIApplication.shared.isProtectedDataAvailable)
            if !moved {
                failure = "The server has not signed this iPhone out yet. Finish on the new iPhone, then check again."
            }
        } catch PhoneHandoffError.keysNotDeleted {
            failure = "The server signed this iPhone out, but not all keys could be deleted. The app tries again when you open it next time."
        } catch PhoneHandoffError.keysKept {
            failure = "The server signed this iPhone out, but this account's keys are still on it. Free some storage, then tap Check again. If they stay, only deleting the app deletes them, and with them every recovery you set aside."
        } catch {
            failure = "The server could not be asked. Try again in a moment."
        }
    }
}
