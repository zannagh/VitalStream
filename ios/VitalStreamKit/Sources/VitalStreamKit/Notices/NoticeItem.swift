import Foundation

/// One notice of the server's feed. The server sends the kind of event and what it concerns, never health values.
public struct NoticeItem: Identifiable, Equatable, Sendable, Decodable {
    public struct Device: Equatable, Sendable, Decodable {
        public let model: String
        public let enrolledAt: Date

        public init(model: String, enrolledAt: Date) {
            self.model = model
            self.enrolledAt = enrolledAt
        }
    }

    public struct Credential: Equatable, Sendable, Decodable {
        public let id: UUID
        public let name: String

        public init(id: UUID, name: String) {
            self.id = id
            self.name = name
        }
    }

    public let id: UUID
    public let kind: String
    public let group: String?
    public let device: Device?
    public let credential: Credential?
    public let createdAt: Date
    /// Read on the server's web page.
    public let read: Bool

    public init(
        id: UUID, kind: String, group: String? = nil, device: Device? = nil, credential: Credential? = nil,
        createdAt: Date, read: Bool = false
    ) {
        self.id = id
        self.kind = kind
        self.group = group
        self.device = device
        self.credential = credential
        self.createdAt = createdAt
        self.read = read
    }

    /// The sentence for the kind, then what it concerns. Names come from the server or another device, so they are
    /// shortened and stripped of control characters before they are shown.
    public var text: String {
        var parts = [NoticeText.sentence(for: kind)]
        if let group {
            parts.append("Group: \(Self.clean(group)).")
        }
        if let device {
            parts.append("Phone: \(Self.clean(device.model)).")
        }
        if let credential {
            parts.append("Credential: \(Self.clean(credential.name)).")
        }
        return parts.joined(separator: " ")
    }

    static func clean(_ text: String) -> String {
        let printable = text.unicodeScalars.filter { !CharacterSet.controlCharacters.contains($0) }
        return String(String.UnicodeScalarView(printable).prefix(60))
    }
}
