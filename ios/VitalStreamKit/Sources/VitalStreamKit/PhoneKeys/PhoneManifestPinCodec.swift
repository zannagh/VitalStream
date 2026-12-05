import Foundation

/// The pin and its parts in the slot file, field by field in declaration order. Lists are a count, then their items, so
/// no field outgrows the 64 KiB limit of one canonical field. The server stores pins the same way (shared vector
/// `vs1/phone-pin.json`).
enum PhoneManifestPinCodec {
    /// A pin on its own, as the shared vector holds it.
    static func encode(_ pin: PhoneManifestPin) throws -> Data {
        try CanonWriter.encode { try write(pin, &$0) }
    }

    /// Reads a pin on its own and refuses any bytes that are not exactly its encoding.
    static func decode(_ encoded: Data) throws -> PhoneManifestPin {
        var reader = CanonReader(encoded)
        let pin = try read(&reader)
        try reader.ensureEnd()
        guard try encode(pin) == encoded else {
            throw VS1Error.malformedEncoding
        }
        return pin
    }

    static func write(_ pin: PhoneManifestPin, _ writer: inout CanonWriter) throws {
        try writer.add(pin.userId)
        try writer.add(pin.identityKey)
        try writer.add(pin.keyEpoch)
        try writer.add(pin.counter)
        try writer.add(pin.signedAtMs)
        try writer.add(pin.manifestHash)
        try writer.add(pin.phone.phoneId)
        try writer.add(pin.phone.sealingKey)
        try writer.add(pin.phone.uploadKey)
        try writeList(pin.groups, &writer) { mark, writer in
            try writer.add(mark.group)
            try writer.add(mark.groupEpoch)
            try writer.add(mark.publicKey)
            try writer.add(mark.keyEpoch)
        }
        try writeList(pin.listed, &writer) { key, writer in
            try writer.add(key.group)
            try writer.add(key.groupEpoch)
            try writer.add(key.publicKey)
        }
        try writeList(pin.grants, &writer) { try $1.add($0.grantId); try $1.add($0.hash) }
        try writeList(pin.recent, &writer, write: writeStep)
        try writeList(pin.notBeforeMs.map { [$0] } ?? [], &writer) { try $1.add($0) }
        try writeList(pin.usedKeys.sorted { $0.lexicographicallyPrecedes($1) }, &writer) { try $1.add($0) }
    }

    static func read(_ reader: inout CanonReader) throws -> PhoneManifestPin {
        PhoneManifestPin(
            userId: try reader.readUUID(), identityKey: try reader.readField(), keyEpoch: try reader.readInt64(),
            counter: try reader.readInt64(), signedAtMs: try reader.readInt64(), manifestHash: try reader.readField(),
            phone: ManifestPhone(phoneId: try reader.readUUID(), sealingKey: try reader.readField(), uploadKey: try reader.readField()),
            groups: try readList(&reader) { reader in
                GroupKeyMark(group: try readText(&reader), groupEpoch: try reader.readInt64(), publicKey: try reader.readField(),
                             keyEpoch: try reader.readInt64())
            },
            listed: try readList(&reader) { reader in
                ManifestGroupKey(group: try readText(&reader), groupEpoch: try reader.readInt64(), publicKey: try reader.readField())
            },
            grants: try readList(&reader) { ManifestGrant(grantId: try $0.readUUID(), hash: try $0.readField()) },
            recent: try readList(&reader, read: readStep),
            notBeforeMs: try readList(&reader) { try $0.readInt64() }.first,
            usedKeys: Set(try readList(&reader) { try $0.readField() }))
    }

    static func writeList<Item>(
        _ items: [Item], _ writer: inout CanonWriter, write: (Item, inout CanonWriter) throws -> Void
    ) throws {
        try writer.add(Int64(items.count))
        for item in items {
            try write(item, &writer)
        }
    }

    static func readList<Item>(_ reader: inout CanonReader, read: (inout CanonReader) throws -> Item) throws -> [Item] {
        let count = try reader.readInt64()
        guard count >= 0, count <= 1_000_000 else {
            throw VS1Error.malformedEncoding
        }
        var items: [Item] = []
        for _ in 0..<count {
            items.append(try read(&reader))
        }
        return items
    }

    private static func writeStep(_ step: ManifestStep, _ writer: inout CanonWriter) throws {
        try writer.add(step.counter)
        try writer.add(step.signedAtMs)
        try writer.add(step.change.rawValue)
        try writer.add(Int64(step.identityChanged ? 1 : 0))
        try writer.add(Int64(step.phoneChanged ? 1 : 0))
        try writeList(step.groupsChanged, &writer) { try $1.add($0) }
        try writeList(step.grantsAdded, &writer) { try $1.add($0) }
        try writeList(step.grantsRemoved, &writer) { try $1.add($0) }
    }

    private static func readStep(_ reader: inout CanonReader) throws -> ManifestStep {
        let counter = try reader.readInt64()
        let signedAtMs = try reader.readInt64()
        guard let change = KeyChangeKind(rawValue: try reader.readInt64()) else {
            throw VS1Error.malformedEncoding
        }
        return ManifestStep(
            counter: counter, signedAtMs: signedAtMs, change: change,
            identityChanged: try readFlag(&reader), phoneChanged: try readFlag(&reader),
            groupsChanged: try readList(&reader, read: readText),
            grantsAdded: try readList(&reader) { try $0.readUUID() },
            grantsRemoved: try readList(&reader) { try $0.readUUID() })
    }

    private static func readText(_ reader: inout CanonReader) throws -> String {
        String(decoding: try reader.readField(), as: UTF8.self)
    }

    private static func readFlag(_ reader: inout CanonReader) throws -> Bool {
        switch try reader.readInt64() {
        case 0:
            return false
        case 1:
            return true
        default:
            throw VS1Error.malformedEncoding
        }
    }
}
