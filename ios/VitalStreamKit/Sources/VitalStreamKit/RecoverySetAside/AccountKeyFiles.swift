import Foundation

/// The active slot and key file of one account, as raw bytes: what setting a recovery aside moves out of the way and
/// continuing it puts back. A file is only ever removed when a parked copy holds the same bytes; otherwise it is archived.
struct AccountKeyFiles: Sendable {
    let folder: URL
    let userId: UUID
    let willChange: @Sendable () throws -> Void

    private var slotName: String {
        "\(userId.uuidString.lowercased()).slot"
    }

    private var keysName: String {
        PhoneRootKeyStore.fileName(userId)
    }

    func read() throws -> (slot: Data?, keys: Data?) {
        (try SlotFiles.read(folder.appendingPathComponent(slotName)), try SlotFiles.read(folder.appendingPathComponent(keysName)))
    }

    /// Removes the active files `copy` holds byte for byte.
    func remove(heldBy copy: ParkedRecovery) throws {
        try each(copy) { name, active, kept in
            guard let active, active == kept else {
                return
            }
            try willChange()
            try SlotFiles.remove(folder, name)
        }
    }

    /// The active files, when the key file is there and `copy` holds another one or none.
    func others(than copy: ParkedRecovery) throws -> (slot: Data?, keys: Data)? {
        let active = try read()
        guard let keys = active.keys, keys != copy.keys else {
            return nil
        }
        return (active.slot, keys)
    }

    /// Archives the active files, except those `copy` holds byte for byte.
    func archive(exceptHeldBy copy: ParkedRecovery? = nil) throws {
        try each(copy) { name, active, kept in
            guard let active, active != kept else {
                return
            }
            try willChange()
            try SlotFiles.keepArchived(folder, name)
            try willChange()
            try SlotFiles.remove(folder, name)
        }
    }

    /// Writes back what is missing, the slot first; a file that is there stays.
    func restore(from copy: ParkedRecovery) throws {
        try each(copy) { name, active, kept in
            guard active == nil, let kept else {
                return
            }
            try willChange()
            try SlotFiles.write(kept, folder, name, exclusive: true)
        }
    }

    private func each(_ copy: ParkedRecovery?, _ body: (_ name: String, _ active: Data?, _ kept: Data?) throws -> Void) throws {
        for (name, kept) in [(slotName, copy?.slot), (keysName, copy?.keys)] {
            try SlotFiles.locked(folder, name) {
                try body(name, try SlotFiles.read(folder.appendingPathComponent(name)), kept)
            }
        }
    }
}
