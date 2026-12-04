import Foundation

/// A slot as bytes: every field, in one piece. A field added to the slot or the pin must be added here; a test counts them.
enum PhoneManifestSlotCodec {
    private static let version: Int64 = 1

    static func encode(_ slot: PhoneManifestSlot) throws -> Data {
        try CanonWriter.encode { writer in
            try writer.addASCII("VS1")
            try writer.addASCII("phone-slot")
            try writer.add(version)
            try writeBase(slot.base, &writer)
            try PhoneManifestPinCodec.writeList(slot.unconfirmed, &writer) { try $1.add($0) }
            try PhoneManifestPinCodec.writeList(slot.sent, &writer) { try $1.add($0) }
            try writer.add(Int64(slot.futureRun.measured))
            try writer.add(Int64(slot.futureRun.unmeasured))
        }
    }

    static func decode(_ encoded: Data) throws -> PhoneManifestSlot {
        var reader = CanonReader(encoded)
        try reader.expect("VS1")
        try reader.expect("phone-slot")
        guard try reader.readInt64() == version else {
            throw VS1Error.malformedEncoding
        }
        let base = try readBase(&reader)
        let unconfirmed = try PhoneManifestPinCodec.readList(&reader) { try $0.readField() }
        let sent = try PhoneManifestPinCodec.readList(&reader) { try $0.readField() }
        let futureRun = FutureRunCount(measured: try readCount(&reader), unmeasured: try readCount(&reader))
        try reader.ensureEnd()
        return PhoneManifestSlot(base: base, unconfirmed: unconfirmed, sent: sent, futureRun: futureRun)
    }

    private static func writeBase(_ base: PhoneManifestBase, _ writer: inout CanonWriter) throws {
        switch base {
        case .newAccount:
            try writer.add(Int64(0))
        case .serverKeys(let signed, let pin):
            try writer.add(Int64(1))
            try writer.add(signed)
            try writer.add(pin.userId)
            try writer.add(pin.identityKey)
            try writer.add(pin.keyEpoch)
            try writer.add(pin.counter)
            try writer.add(pin.manifestHash)
        case .confirmed(let pin):
            try writer.add(Int64(2))
            try PhoneManifestPinCodec.write(pin, &writer)
        }
    }

    private static func readBase(_ reader: inout CanonReader) throws -> PhoneManifestBase {
        switch try reader.readInt64() {
        case 0:
            return .newAccount
        case 1:
            let signed = try reader.readField()
            let pin = ManifestPin(userId: try reader.readUUID(), identityKey: try reader.readField(), keyEpoch: try reader.readInt64(),
                                  counter: try reader.readInt64(), manifestHash: try reader.readField())
            return .serverKeys(signed: signed, pin: pin)
        case 2:
            return .confirmed(try PhoneManifestPinCodec.read(&reader))
        default:
            throw VS1Error.malformedEncoding
        }
    }

    private static func readCount(_ reader: inout CanonReader) throws -> Int {
        let count = try reader.readInt64()
        guard count >= 0, count <= Int64(PhoneManifestCorrections.maxRun + 1) else {
            throw VS1Error.malformedEncoding
        }
        return Int(count)
    }
}
