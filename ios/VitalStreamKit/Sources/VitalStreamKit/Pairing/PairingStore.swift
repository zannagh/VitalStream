import Foundation
import Observation

/// Drives pairing from the first screen to a paired phone: a QR code, "Is this your server?", enrollment, and later
/// changing the server; and, for an owner who lost the phone with the keys, sign-in to make this app the recovery
/// device. Each action does something only in the state it belongs to. Leaving a step starts a new one (`step`), and an answer for a step the person already left is dropped.
@MainActor
@Observable
public final class PairingStore {
    public internal(set) var state = PairingState.loading
    /// Shown on the current screen after something did not work.
    public internal(set) var notice: String?
    public internal(set) var isWorking = false

    @ObservationIgnored let credentials: any CredentialStore
    @ObservationIgnored let apple: any AppleAuthorizing
    @ObservationIgnored let passkeys: any PasskeyAuthorizing
    @ObservationIgnored let owner: any OwnerAuthenticating
    @ObservationIgnored let session: URLSession
    @ObservationIgnored let device: DeviceDescription
    @ObservationIgnored let now: @Sendable () -> Date
    /// Every use of the device credential goes through it, so a rotation never runs twice at the same time.
    @ObservationIgnored public let deviceSession: DeviceSession
    /// The web session of a sign-in in progress.
    @ObservationIgnored var login: AccountLogin?
    /// The step the person is on.
    @ObservationIgnored var step = UUID()
    /// An enrollment went out, or may have, and how it ended never arrived.
    @ObservationIgnored var mayBeEnrolled = false

    public init(
        credentials: any CredentialStore,
        apple: any AppleAuthorizing,
        passkeys: any PasskeyAuthorizing,
        owner: any OwnerAuthenticating,
        device: DeviceDescription,
        session: URLSession = APISession.make(),
        now: @escaping @Sendable () -> Date = { Date() }
    ) {
        self.credentials = credentials
        self.apple = apple
        self.passkeys = passkeys
        self.owner = owner
        self.device = device
        self.session = session
        self.now = now
        deviceSession = DeviceSession(store: credentials, session: session)
    }

    /// Reads what is stored; again after `.unavailable`.
    public func load() {
        guard state == .loading || state == .unavailable else {
            return
        }
        do {
            if let record = try storedRecord() {
                // A notice from an earlier failed read stays, as before.
                state = record.isRecoveryDevice ? .recovering(record) : record.isSettingUp ? .settingUp(record) : .paired(record)
            } else {
                // A code kept from an enrollment the app was closed during.
                mayBeEnrolled = try credentials.read(.enrollment) != nil
                show(.enterServer, notice: mayBeEnrolled ? PairingTexts.unknownPhone : nil)
            }
        } catch {
            show(.unavailable, notice: PairingTexts.unreadable)
        }
    }

    /// A QR code was read: a pairing code, or a setup code from the web page of a new account (`chosen`: the server the
    /// person picked on the first screen, if any). It is only shown for confirmation: nothing goes to the server it names
    /// yet. The code's server wins once confirmed; the confirm screen says when it is not the chosen one.
    public func scanned(_ text: String, chosen: ServerAddress? = nil) {
        guard state == .enterServer else {
            return
        }
        if let setup = try? PhoneSetupOffer(parsing: text), let proposal = try? PhoneSetupProposal(offer: setup, chosenServer: chosen) {
            show(.confirmSetup(proposal))
            return
        }
        do {
            show(.confirmPairing(try PairingProposal(offer: PairingOffer.parse(text, now: now()), chosenServer: chosen)))
        } catch PairingOfferError.expired {
            notice = PairingTexts.codeExpired
        } catch PairingOfferError.unusableServer {
            notice = PairingTexts.serverNotHTTPS
        } catch {
            notice = PairingTexts.notACode
        }
    }

    public func enterServer(_ text: String) {
        guard state == .enterServer else {
            return
        }
        if let server = ServerAddress(text) {
            show(.confirmServer(server))
        } else {
            notice = PairingTexts.addressFormat
        }
    }

    /// The person said the typed address is theirs.
    public func confirmServer() {
        guard case .confirmServer(let server) = state else {
            return
        }
        login = AccountLogin(server: server, session: session)
        state = .signIn(server)
    }

    /// Back to the first screen, from any step before enrollment starts.
    public func cancel() async {
        switch state {
        case .confirmServer, .signIn:
            break
        case .confirmPairing, .confirmSetup:
            // What an enrollment left behind is of no use without its code.
            try? credentials.wipe()
        default:
            return
        }
        let unfinished = login
        login = nil
        isWorking = false
        startNewStep()
        show(.enterServer, notice: mayBeEnrolled ? PairingTexts.unknownPhone : nil)
        mayBeEnrolled = false
        await unfinished?.end()
    }

    /// Moves to `next` with `notice` (none by default).
    func show(_ next: PairingState, notice text: String? = nil) {
        state = next
        notice = text
    }

    /// The person left the step they were on: whatever answer it still gets is not used.
    func startNewStep() {
        step = UUID()
    }

    /// Marks work under way and returns the step it belongs to.
    func begin() -> UUID {
        isWorking = true
        notice = nil
        return step
    }

    // The record, when the pairing and both device keys are there.
    private func storedRecord() throws -> PairingRecord? {
        guard let data = try credentials.read(.pairing), try credentials.read(.deviceKey) != nil,
              try credentials.read(.deviceSecret) != nil
        else {
            return nil
        }
        return try JSONDecoder().decode(PairingRecord.self, from: data)
    }
}
