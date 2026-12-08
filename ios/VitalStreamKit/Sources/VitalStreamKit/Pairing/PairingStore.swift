import Foundation
import Observation

/// The pairing state machine: QR code or typed URL, sign-in and passphrase, "Is this your server?", enrollment, and
/// changing the server. Every step starts only from the state it belongs to, and an answer that arrives after the
/// person moved on is dropped.
@MainActor
@Observable
public final class PairingStore {
    public internal(set) var state = PairingState.loading
    /// Shown on the current screen after something failed.
    public internal(set) var notice: String?
    public internal(set) var isWorking = false

    @ObservationIgnored let credentials: any CredentialStore
    @ObservationIgnored let apple: any AppleAuthorizing
    @ObservationIgnored let passkeys: any PasskeyAuthorizing
    @ObservationIgnored let owner: any OwnerAuthenticating
    @ObservationIgnored let session: URLSession
    @ObservationIgnored let device: DeviceDescription
    @ObservationIgnored let now: @Sendable () -> Date
    /// The one object through which the device credential is used, so rotation never runs twice at once.
    @ObservationIgnored public let deviceSession: DeviceSession
    @ObservationIgnored var login: AccountLogin?
    /// Grows whenever the person leaves a step.
    @ObservationIgnored var generation = 0
    /// An enrollment was sent, or may have been, and its outcome never arrived.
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

    /// Reads the stored pairing; call again after `.unavailable`.
    public func load() {
        guard state == .loading || state == .unavailable else {
            return
        }
        do {
            guard let stored = try credentials.read(.pairing),
                  try credentials.read(.deviceKey) != nil,
                  try credentials.read(.deviceSecret) != nil
            else {
                // An enrollment the app was closed during.
                mayBeEnrolled = try credentials.read(.enrollment) != nil
                notice = mayBeEnrolled ? Self.unknownPhoneHint : nil
                state = .enterServer
                return
            }
            let record = try JSONDecoder().decode(PairingRecord.self, from: stored)
            state = record.isRecoveryDevice ? .recovering(record) : .paired(record)
        } catch {
            state = .unavailable
            notice = "The pairing could not be read. Unlock the iPhone and try again."
        }
    }

    /// A QR code was read. Nothing is sent anywhere before the person confirms.
    public func scanned(_ text: String) {
        guard state == .enterServer else {
            return
        }
        do {
            state = .confirmPairing(try PairingProposal(offer: PairingOffer.parse(text, now: now())))
            notice = nil
        } catch PairingOfferError.expired {
            notice = "This pairing code has expired. Show a new one on the server's web page."
        } catch PairingOfferError.unusableServer {
            notice = "This code names a server the app does not connect to. The server must use HTTPS."
        } catch {
            notice = "This is not a VitalStream pairing code."
        }
    }

    public func enterServer(_ text: String) {
        guard state == .enterServer else {
            return
        }
        guard let server = ServerAddress(text) else {
            notice = "Enter the server's HTTPS address without a path, for example https://health.example.org."
            return
        }
        notice = nil
        state = .confirmServer(server)
    }

    /// The person confirmed the typed address.
    public func confirmServer() {
        guard case .confirmServer(let server) = state else {
            return
        }
        login = AccountLogin(server: server, session: session)
        state = .signIn(server)
    }

    /// Back to the start from any step before enrollment.
    public func cancel() async {
        switch state {
        case .confirmServer, .signIn, .passphrase:
            break
        case .confirmPairing:
            // Whatever an unfinished enrollment stored is of no use any more.
            try? credentials.wipe()
        default:
            return
        }
        generation += 1
        let ended = login
        login = nil
        isWorking = false
        notice = mayBeEnrolled ? Self.unknownPhoneHint : nil
        mayBeEnrolled = false
        state = .enterServer
        await ended?.end()
    }
}
