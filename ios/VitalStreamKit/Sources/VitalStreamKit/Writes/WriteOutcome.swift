import Foundation

/// How the phone ended an item, kept so the same item is never applied or asked about twice.
public enum WriteOutcome: Codable, Equatable, Sendable {
    /// Written (or, for a delete, removed); `sample` is the sample's uuid.
    case applied(sample: UUID)
    case rejected(WriteRejection)

    var rejection: WriteRejection? {
        if case .rejected(let reason) = self {
            return reason
        }
        return nil
    }
}

extension WriteRejection: Codable {}
