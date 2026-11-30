import Foundation
import Testing
@testable import VitalStreamKit

/// `test/vectors/vs1/canon.json`: every case encodes to the listed bytes and reads back field by field.
struct CanonVectorTests {
    @Test func everyCaseEncodesToTheVectorBytes() throws {
        let vectors = try VectorFile.load("vs1/canon.json")
        let cases = try vectors["cases"].array
        #expect(cases.count == 8)
        for item in cases {
            let name = try item["name"].string
            let encoded = try CanonWriter.encode { writer in
                for field in try item["fields"].array {
                    try Self.add(field, to: &writer)
                }
            }
            #expect(encoded == (try item["encoded"].hex), "\(name)")
        }
    }

    @Test func everyCaseReadsBack() throws {
        let vectors = try VectorFile.load("vs1/canon.json")
        for item in try vectors["cases"].array {
            var reader = CanonReader(try item["encoded"].hex)
            for field in try item["fields"].array {
                try Self.expectRead(field, from: &reader)
            }
            try reader.ensureEnd()
        }
    }

    @Test func malformedEncodingsAreRefused() {
        var short = CanonReader(Data([0x00]))
        #expect(throws: VS1Error.malformedEncoding) { try short.readField() }
        var overlong = CanonReader(Data([0x00, 0x03, 0x41]))
        #expect(throws: VS1Error.malformedEncoding) { try overlong.readField() }
        var leftover = CanonReader(Data([0x00, 0x00, 0x00]))
        #expect(throws: Never.self) { try leftover.readField() }
        #expect(throws: VS1Error.malformedEncoding) { try leftover.ensureEnd() }
    }

    @Test func identifiersMustBePrintableASCII() {
        var writer = CanonWriter()
        #expect(throws: VS1Error.invalidField) { try writer.addASCII("") }
        #expect(throws: VS1Error.invalidField) { try writer.addASCII("with space") }
        #expect(throws: VS1Error.invalidField) { try writer.addASCII("Grüße") }
        #expect(throws: VS1Error.invalidField) { try writer.add(Data(count: CanonWriter.maxFieldLength + 1)) }
    }

    private static func add(_ field: JSON, to writer: inout CanonWriter) throws {
        if !field["utf8"].isNull {
            try writer.add(try field["utf8"].string)
        } else if !field["uuid"].isNull {
            try writer.add(try field["uuid"].uuid)
        } else if !field["int64"].isNull {
            try writer.add(try field["int64"].int64)
        } else {
            try writer.add(try field["hex"].hex)
        }
    }

    private static func expectRead(_ field: JSON, from reader: inout CanonReader) throws {
        if !field["utf8"].isNull {
            #expect(try reader.readField() == Data(try field["utf8"].string.utf8))
        } else if !field["uuid"].isNull {
            #expect(try reader.readUUID() == (try field["uuid"].uuid))
        } else if !field["int64"].isNull {
            #expect(try reader.readInt64() == (try field["int64"].int64))
        } else {
            #expect(try reader.readField() == (try field["hex"].hex))
        }
    }
}
