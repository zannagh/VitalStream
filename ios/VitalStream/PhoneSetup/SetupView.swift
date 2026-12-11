import SwiftUI
import VitalStreamKit

/// After the enrolment with a setup QR: Face ID, then the phone checks the server holds no keys for the account and makes
/// them, then the recovery kit (`SetupKitView`). After a restart it first asks whether the server already stored its
/// genesis, and if so the setup is done. If this iPhone still holds the account's keys from before a reset, Face ID
/// confirms the reset instead, and the old keys are set aside (kept, never used again) once the server proved it holds
/// none.
struct SetupView: View {
    let record: PairingRecord

    @Environment(PairingStore.self) private var pairing
    @State private var prepared: PhoneSetupPrepared?
    @State private var isChecking = true
    @State private var isWorking = false
    @State private var failure: String?

    private var flow: PhoneSetupFlow {
        pairing.phoneSetupFlow(record: record)
    }

    var body: some View {
        if let prepared {
            SetupKitView(prepared: prepared, flow: flow) { pairing.setupFinished() }
        } else {
            start
                .task { await settle() }
        }
    }

    private var start: some View {
        Form {
            NoticeSection()
            Section {
                ScreenHeader(
                    symbol: "key", title: "Make your account's keys",
                    message: "This iPhone makes the keys that lock your health data. The server never holds them.")
            }
            if let failure {
                Section { Text(failure).foregroundStyle(.red) }
            }
            Section {
                Button("Make the keys", systemImage: "faceid") { Task { await prepare() } }
                    .disabled(isChecking || isWorking)
            } footer: {
                Text("After Face ID, write down the recovery kit this iPhone shows. It recovers the keys if this iPhone is lost.")
            }
            Section {
                Button("Start again with a new code", systemImage: "arrow.uturn.backward", role: .destructive) {
                    pairing.abandonSetup()
                }
                .disabled(isWorking)
            } footer: {
                Text("This removes the setup from this iPhone only. The server keeps this iPhone until its setup page "
                    + "shows a new code at least an hour after this iPhone connected to it; scan that code then.")
            }
        }
    }

    /// A genesis sent before the app stopped may be stored already.
    private func settle() async {
        isChecking = true
        defer { isChecking = false }
        let done = try? await flow.settleUnfinished(
            slotFolder: try PhoneMoveView.folder(), protectedDataAvailable: UIApplication.shared.isProtectedDataAvailable)
        if done == true {
            pairing.setupFinished()
        }
    }

    private func prepare() async {
        failure = nil
        isWorking = true
        defer { isWorking = false }
        do {
            let folder = try PhoneMoveView.folder()
            let available = UIApplication.shared.isProtectedDataAvailable
            var reset: OwnerResetConfirmation?
            if try flow.holdsSlotFromBefore(slotFolder: folder, protectedDataAvailable: available) {
                guard let confirmed = await confirmReset() else {
                    return
                }
                reset = confirmed
            } else {
                guard await SystemOwnerAuthenticator().authenticate(reason: "Make this account's keys on this iPhone") else {
                    return
                }
            }
            let made = try await flow.prepare()
            if let reset {
                try flow.startAgainAfterReset(made, confirmed: reset, slotFolder: folder, protectedDataAvailable: available)
            }
            prepared = made
        } catch PhoneManifestSigningError.newAccountUnproven {
            // The server may hold this iPhone's own genesis, sent before the app stopped.
            await settle()
            failure = "The server did not confirm that this account is new. Nothing was made. Show a new code on the setup "
                + "page and try again."
        } catch PhoneManifestSigningError.resetUnconfirmed {
            failure = "The Face ID confirmation is too old. Try again."
        } catch is PhoneManifestSigningError {
            failure = "This iPhone's key store cannot be used now. Unlock it and try again."
        } catch {
            failure = "The server could not be reached. Try again."
        }
    }

    /// This iPhone still holds the account's keys from before a reset: the owner confirms the reset with Face ID, for a
    /// reason that names the account's server.
    private func confirmReset() async -> OwnerResetConfirmation? {
        guard let userId = record.accountId else {
            return nil
        }
        let host = record.server.host
        return await OwnerResetConfirmation.afterOwnerAuthentication(
            userId: userId, accountName: host,
            reason: "Your account on \(host) was reset. Set this iPhone's old keys aside and make new ones")
    }
}
