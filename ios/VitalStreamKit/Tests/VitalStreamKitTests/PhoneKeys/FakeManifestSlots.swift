import Foundation

@testable import VitalStreamKit

/// Slots in memory. A lock per account, and a store that can be told to fail.
final class FakeManifestSlots: PhoneManifestSlots, @unchecked Sendable {
    private let lock = NSLock()
    private var slots: [UUID: PhoneManifestSlot]
    private var storeFails = false

    init(_ slots: [UUID: PhoneManifestSlot]) {
        self.slots = slots
    }

    func slot(_ userId: UUID) -> PhoneManifestSlot? {
        lock.withLock { slots[userId] }
    }

    func failStoring(_ fails: Bool) {
        lock.withLock { storeFails = fails }
    }

    func update<Result>(_ userId: UUID, _ body: (inout PhoneManifestSlot) throws -> Result) throws -> Result {
        lock.lock()
        defer { lock.unlock() }
        guard var slot = slots[userId] else {
            throw PhoneManifestSigningError.noSlot
        }
        let result = try body(&slot)
        if storeFails {
            throw VectorError.missing
        }
        slots[userId] = slot
        return result
    }
}
