import Foundation

/// Durable signing state, one locked slot per account.
///
/// `update` runs `body` alone for that account: a second caller, also in another process, waits and then sees the stored
/// result. A changed slot is stored as one piece before `update` returns; if `body` or storing throws, the old slot stays.
/// An account without a slot throws, so a lost slot never looks like a new account.
protocol PhoneManifestSlots: Sendable {
    func update<Result>(_ userId: UUID, _ body: (inout PhoneManifestSlot) throws -> Result) throws -> Result
}
