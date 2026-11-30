import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// The per-key seal limit and the wiping of plaintext buffers.
struct SealLimitAndWipeTests {
    private let context = DataKeyContext(userId: UUID(), group: "vitals", groupEpoch: 1)

    private var aad: SampleAAD {
        SampleAAD(userId: context.userId, sampleUUID: UUID(), type: "HKQuantityTypeIdentifierHeartRate",
                  startMicros: 1, endMicros: 2, sourceId: UUID(), payloadVersion: 1)
    }

    @Test func theServersLimitApplies() {
        #expect(DataKey.maxSeals == 1 << 20)
    }

    @Test func sealingStopsAtTheLimit() throws {
        let dataKey = try DataKey(key: SymmetricKey(size: .bits256), context: context, sealLimit: 3)
        for _ in 0..<3 {
            _ = try SamplePayloadCipher.seal(Data("synthetic".utf8), aad: aad, dataKey: dataKey)
        }
        #expect(throws: VS1Error.sealLimitReached) {
            try SamplePayloadCipher.seal(Data("synthetic".utf8), aad: aad, dataKey: dataKey)
        }
    }

    @Test func copiesOfADataKeyShareOneCount() throws {
        let original = try DataKey(key: SymmetricKey(size: .bits256), context: context, sealLimit: 2)
        let copy = original
        _ = try SamplePayloadCipher.seal(Data(), aad: aad, dataKey: original)
        _ = try SamplePayloadCipher.seal(Data(), aad: aad, dataKey: copy)
        #expect(throws: VS1Error.sealLimitReached) { try SamplePayloadCipher.seal(Data(), aad: aad, dataKey: original) }
    }

    @Test func refusedSamplesDoNotCount() throws {
        let dataKey = try DataKey(key: SymmetricKey(size: .bits256), context: context, sealLimit: 1)
        let other = SampleAAD(userId: UUID(), sampleUUID: UUID(), type: aad.type, startMicros: 1, endMicros: 2,
                              sourceId: UUID(), payloadVersion: 1)
        #expect(throws: VS1Error.wrongUserOrGroup) { try SamplePayloadCipher.seal(Data(), aad: other, dataKey: dataKey) }
        _ = try SamplePayloadCipher.seal(Data(), aad: aad, dataKey: dataKey)
    }

    @Test func wipeZeroesWholeBuffersAndSlices() {
        var whole = Data(repeating: 0xab, count: 64)
        whole.wipe()
        #expect(whole == Data(count: 64))
        var slice = Data(repeating: 0xcd, count: 80)[8..<72]
        slice.wipe()
        #expect(slice.count == 64)
        #expect(slice.allSatisfy { $0 == 0 })
    }

    @Test func unpadReadsASliceInPlace() throws {
        let padded = PayloadPadding.pad(Data("synthetic".utf8))
        let framed = Data(repeating: 0xff, count: 12) + padded + Data(repeating: 0xee, count: 16)
        let slice = framed[12..<(12 + padded.count)]
        #expect(slice.startIndex == 12)
        #expect(try PayloadPadding.unpad(slice) == Data("synthetic".utf8))
    }
}
