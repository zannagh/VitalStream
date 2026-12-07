import Foundation

/// What the move QR on the web page holds (`docs/phone-keys.md`, vector `vs1/move-qr.json`): the server, the account, the
/// move and its one-time code. The phone refuses a QR for another server or account than its own.
public struct PhoneMoveOffer: Equatable, Sendable {
    public static let type = "vs-phone-move"
    static let fields: Set<String> = ["v", "type", "server", "account", "move", "code"]
    static let codeSize = 16

    public let server: String
    public let accountId: UUID
    public let moveId: UUID
    public let code: Data

    /// Reads the QR text strictly: exactly the listed fields, version 1, canonical encodings, a 16-byte code.
    public init(parsing text: String) throws {
        guard text.utf8.count <= BrowserReaderOffer.maxTextBytes,
              let json = try? JSONSerialization.jsonObject(with: Data(text.utf8)) as? [String: Any],
              Set(json.keys) == Self.fields,
              let version = json["v"] as? NSNumber, CFGetTypeID(version) != CFBooleanGetTypeID(), !CFNumberIsFloatType(version),
              version.stringValue == "1",
              json["type"] as? String == Self.type,
              let server = json["server"] as? String, BrowserReaderOffer.isOrigin(server),
              let account = (json["account"] as? String).flatMap(BrowserReaderOffer.uuid),
              let move = (json["move"] as? String).flatMap(BrowserReaderOffer.uuid),
              let code = (json["code"] as? String).flatMap(BrowserReaderOffer.base64URL), code.count == Self.codeSize
        else {
            throw BrowserReaderOfferError.malformed
        }
        (self.server, accountId, moveId, self.code) = (server, account, move, code)
    }

    /// Refuses a move for another server than the one this phone is paired with, or another account than its own.
    public func requireFor(server pairedOrigin: String, account ownAccount: UUID) throws {
        guard server == pairedOrigin else { throw BrowserReaderOfferError.otherServer }
        guard accountId == ownAccount else { throw BrowserReaderOfferError.otherAccount }
    }
}
