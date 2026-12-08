import Foundation

/// What the new phone's QR code holds for a move between phones (docs/phone-keys.md, a new phone): the server, the
/// account, the new phone's device id and new upload key, a one-time X25519 key and a secret. The old phone takes the
/// target only from here, never from the server, and shows the upload key's words for the owner to compare.
public struct PhoneHandoffOffer: Equatable, Sendable {
    public static let type = "vs-phone-handoff"
    static let fields: Set<String> = ["v", "type", "server", "account", "device", "upload", "key", "secret"]
    static let secretSize = 16

    public let server: String
    public let accountId: UUID
    public let deviceId: UUID
    public let uploadKey: Data
    public let oneTimeKey: Data
    public let secret: Data

    init(server: String, accountId: UUID, deviceId: UUID, uploadKey: Data, oneTimeKey: Data, secret: Data) {
        (self.server, self.accountId, self.deviceId) = (server, accountId, deviceId)
        (self.uploadKey, self.oneTimeKey, self.secret) = (uploadKey, oneTimeKey, secret)
    }

    /// Reads the QR text strictly: exactly the listed fields, version 1, canonical encodings, 32-byte keys, a 16-byte secret.
    public init(parsing text: String) throws {
        guard text.utf8.count <= BrowserReaderOffer.maxTextBytes,
              let json = try? JSONSerialization.jsonObject(with: Data(text.utf8)) as? [String: Any],
              Set(json.keys) == Self.fields,
              let version = json["v"] as? NSNumber, CFGetTypeID(version) != CFBooleanGetTypeID(), !CFNumberIsFloatType(version),
              version.stringValue == "1",
              json["type"] as? String == Self.type,
              let server = json["server"] as? String, BrowserReaderOffer.isOrigin(server),
              let account = (json["account"] as? String).flatMap(BrowserReaderOffer.uuid),
              let device = (json["device"] as? String).flatMap(BrowserReaderOffer.uuid),
              let upload = (json["upload"] as? String).flatMap(BrowserReaderOffer.base64URL), upload.count == 32,
              let key = (json["key"] as? String).flatMap(BrowserReaderOffer.base64URL), key.count == 32,
              PublicKeyRules.isAcceptableX25519(key),
              let secret = (json["secret"] as? String).flatMap(BrowserReaderOffer.base64URL), secret.count == Self.secretSize
        else {
            throw BrowserReaderOfferError.malformed
        }
        self.init(server: server, accountId: account, deviceId: device, uploadKey: upload, oneTimeKey: key, secret: secret)
    }

    /// The text for the QR code.
    public var text: String {
        let fields: [String: Any] = [
            "v": 1, "type": Self.type, "server": server, "account": accountId.uuidString.lowercased(),
            "device": deviceId.uuidString.lowercased(), "upload": Base64URL.encode(uploadKey), "key": Base64URL.encode(oneTimeKey),
            "secret": Base64URL.encode(secret),
        ]
        let data = (try? JSONSerialization.data(withJSONObject: fields, options: [.sortedKeys])) ?? Data()
        return String(decoding: data, as: UTF8.self)
    }

    /// The new upload key's eight words, which both phones show for the owner to compare.
    public var words: [String] {
        (try? FingerprintWords.words(for: Fingerprint.of(uploadKey, role: .phoneUpload))) ?? []
    }

    /// Refuses a QR code for another server or account than this phone's.
    public func requireFor(server pairedOrigin: String, account ownAccount: UUID) throws {
        guard server == pairedOrigin else { throw BrowserReaderOfferError.otherServer }
        guard accountId == ownAccount else { throw BrowserReaderOfferError.otherAccount }
    }

    /// What the old phone's upload key is sealed under: the account, the handoff, the new phone, its upload key and the secret.
    func sealInfo(handoffId: UUID) throws -> Data {
        try CanonWriter.encode { writer in
            try writer.add(VS1.name)
            try writer.add(VS1.phoneHandoffSealLabel)
            try writer.add(PhoneManifest.version)
            try writer.add(accountId)
            try writer.add(handoffId)
            try writer.add(deviceId)
            try writer.add(uploadKey)
            try writer.add(secret)
        }
    }
}
