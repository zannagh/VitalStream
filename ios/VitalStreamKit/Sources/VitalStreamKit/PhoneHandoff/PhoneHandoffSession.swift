import CryptoKit
import Foundation

/// The new phone's side of a move between phones before the keys arrive: its new upload key, the one-time key and secret
/// of its QR code. Held in memory only; a new session (and QR code) after a restart.
public struct PhoneHandoffSession: Sendable {
    let upload: Curve25519.Signing.PrivateKey
    let oneTime: Curve25519.KeyAgreement.PrivateKey
    public let offer: PhoneHandoffOffer

    public init(server: String, accountId: UUID, deviceId: UUID) {
        let upload = Curve25519.Signing.PrivateKey()
        let oneTime = Curve25519.KeyAgreement.PrivateKey()
        self.upload = upload
        self.oneTime = oneTime
        offer = PhoneHandoffOffer(
            server: server, accountId: accountId, deviceId: deviceId, uploadKey: upload.publicKey.rawRepresentation,
            oneTimeKey: oneTime.publicKey.rawRepresentation,
            secret: SymmetricKey(size: SymmetricKeySize(bitCount: PhoneHandoffOffer.secretSize * 8)).withUnsafeBytes { Data($0) })
    }

    /// Opens the old phone's upload key sealed for this session and `handoffId`.
    func open(_ sealed: HPKESealed, handoffId: UUID) throws -> Curve25519.Signing.PrivateKey {
        var raw = try VS1HPKE.open(sealed, with: oneTime, info: try offer.sealInfo(handoffId: handoffId))
        defer {
            raw.resetBytes(in: 0..<raw.count)
        }
        return try Curve25519.Signing.PrivateKey(rawRepresentation: raw)
    }
}
