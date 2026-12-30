import Foundation
import Observation

/// Drives pairing from the first screen to a paired phone: a QR code, "Is this your server?", enrollment, and later
/// changing the server; and, for an owner who lost the phone with the keys or moves to a new one, the recovery QR that
/// makes this app the recovery device. Each action does something only in the state it belongs to. Leaving a step starts a new one (`step`), and an answer for a step the person already left is dropped.
@MainActor
@Observable
public final class PairingStore {
    public internal(set) var state = PairingState.loading
    /// Shown on the current screen after something did not work.
    public internal(set) var notice: String?
    public internal(set) var isWorking = false
    /// The open demo (`enterDemo`), held in memory only; nil otherwise.
    public internal(set) var demo: DemoSession?

    /// The recoveries set aside on this iPhone, for the start page and the settings.
    public internal(set) var setAside: [SetAsideRecovery] = []

    @ObservationIgnored let credentials: any CredentialStore
    @ObservationIgnored let owner: any OwnerAuthenticating
    @ObservationIgnored let session: URLSession
    @ObservationIgnored let device: DeviceDescription
    @ObservationIgnored let now: @Sendable () -> Date
    @ObservationIgnored let recoveryMemory: RecoveryMemory
    /// Every use of the device credential goes through it, so a rotation never runs twice at the same time.
    @ObservationIgnored public let deviceSession: DeviceSession
    /// The one lock around every step of a recovery (`RecoveryTurns`).
    @ObservationIgnored let recoveryTurns = RecoveryTurns()
    @ObservationIgnored let phoneKeys: PhoneKeysPlace?
    /// The device the owner is unpairing: a 401 to another request meanwhile says nothing new.
    @ObservationIgnored var leavingDevice: UUID?
    /// The recovery device whose change of keys may have reached the server, though no answer came (`PhoneSendFailure`).
    var unansweredSend: UUID?
    /// The recovery device whose last send failed, for whatever reason.
    var failedSend: UUID?
    /// The step the person is on.
    @ObservationIgnored var step = UUID()
    /// An enrollment went out, or may have, and how it ended never arrived.
    @ObservationIgnored var mayBeEnrolled = false

    public init(
        credentials: any CredentialStore,
        owner: any OwnerAuthenticating,
        device: DeviceDescription,
        session: URLSession = APISession.make(),
        recoveryMemory: RecoveryMemory? = nil,
        phoneKeys: PhoneKeysPlace? = nil,
        now: @escaping @Sendable () -> Date = { Date() }
    ) {
        self.credentials = credentials
        self.owner = owner
        self.device = device
        self.session = session
        self.now = now
        self.recoveryMemory = recoveryMemory ?? RecoveryMemory()
        self.phoneKeys = phoneKeys
        let listener = UnpairedListener()
        deviceSession = DeviceSession(store: credentials, session: session) { await listener.unpaired($0) }
        listener.store = self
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

    /// A QR code was read: a setup code from the web page of a new account, or a recovery code (`chosen`: the server the
    /// person picked on the first screen, if any). It is only shown for confirmation: nothing goes to the server it names
    /// yet. The code's server wins once confirmed; the confirm screen says when it is not the chosen one. A pairing code
    /// of earlier versions is no longer taken: the notice says where to get a setup or recovery code instead.
    public func scanned(_ text: String, chosen: ServerAddress? = nil) {
        guard state == .enterServer, demo == nil else {
            return
        }
        if let setup = try? PhoneSetupOffer(parsing: text), let proposal = try? PhoneSetupProposal(offer: setup, chosenServer: chosen) {
            show(.confirmSetup(proposal))
            return
        }
        if let recovery = try? PhoneSetupOffer(parsing: text, type: PhoneSetupOffer.recoveryType),
           let proposal = try? PhoneSetupProposal(offer: recovery, chosenServer: chosen) {
            show(.confirmRecovery(proposal))
            return
        }
        notice = Self.isRetiredPairingCode(text) ? PairingTexts.pairingCodeRetired : PairingTexts.notACode
    }

    /// Back to the first screen, from any step before enrollment starts.
    public func cancel() async {
        switch state {
        case .confirmSetup, .confirmRecovery:
            // What an enrollment left behind is of no use without its code.
            try? credentials.wipe()
        default:
            return
        }
        isWorking = false
        startNewStep()
        show(.enterServer, notice: mayBeEnrolled ? PairingTexts.unknownPhone : nil)
        mayBeEnrolled = false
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

    // The JSON of an earlier version's pairing QR: a server URL and a code, and no type.
    private static func isRetiredPairingCode(_ text: String) -> Bool {
        guard text.utf8.count <= 2048,
              let object = try? JSONSerialization.jsonObject(with: Data(text.utf8)) as? [String: Any]
        else {
            return false
        }
        return object["serverUrl"] is String && object["code"] is String && object["type"] == nil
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
