import Foundation
import HealthKit
import Testing
@testable import VitalStreamKit

/// Menstrual flow carries `HKMetadataKeyMenstrualCycleStart`: HealthKit refuses to save a sample without it. All values
/// are made up.
struct CycleStartTests {
    private static let flow = "HKCategoryTypeIdentifierMenstrualFlow"
    private let fixture = WriteFixture()

    private func spec(cycleStart: Int?) -> WriteFixture.Spec {
        var spec = WriteFixture.Spec()
        spec.type = Self.flow
        spec.tier = "restricted"
        spec.confirmation = "every"
        spec.value = 2
        spec.unit = nil
        spec.cycleStart = cycleStart
        return spec
    }

    private func verify(_ spec: WriteFixture.Spec) throws -> VerifiedWrite {
        try fixture.verifier.verify(try fixture.item(spec), context: fixture.context) { _, _, _ in false }
    }

    @Test(arguments: [true, false]) func aFlowWriteWithItsCycleStartIsAccepted(starts: Bool) throws {
        let write = try verify(spec(cycleStart: starts ? 1 : 0))
        guard case .create(_, _, _, _, let cycleStart) = write.action else {
            Issue.record("not a create")
            return
        }
        #expect(cycleStart == starts)
        #expect(write.needsConfirmation)
    }

    /// As a server from before the field sends it: the item still opens, and is refused as it cannot be written.
    @Test func aFlowWriteWithoutACycleStartIsRefused() throws {
        #expect(throws: WriteRejection.notAllowed) { try verify(spec(cycleStart: nil)) }
    }

    @Test func aCycleStartOnAnotherTypeIsRefused() throws {
        var other = WriteFixture.Spec()
        other.cycleStart = 1
        #expect(throws: WriteRejection.notAllowed) { try verify(other) }
    }

    @Test(arguments: [-1, 2]) func aCycleStartOtherThan0Or1IsRefused(number: Int) throws {
        #expect(throws: WriteRejection.notAllowed) { try verify(spec(cycleStart: number)) }
    }

    /// Raw value 5 is "no flow": it begins no cycle.
    @Test func noFlowCannotStartACycle() throws {
        var none = spec(cycleStart: 1)
        none.value = 5
        #expect(throws: WriteRejection.notAllowed) { try verify(none) }
        none.cycleStart = 0
        _ = try verify(none)
    }

    @Test(arguments: [true, false]) func theSavedSampleCarriesItAndIsReadBackWithIt(starts: Bool) throws {
        let write = try verify(spec(cycleStart: starts ? 1 : 0))
        guard case .create(let value, _, let start, let end, let cycleStart) = write.action else {
            Issue.record("not a create")
            return
        }
        let metadata = WriteSampleMetadata.make(for: write, cycleStart: cycleStart)
        // Checked before HealthKit sees it: without the key the sample's initialiser raises.
        try #require(metadata[HKMetadataKeyMenstrualCycleStart] as? Bool == starts)
        let type = try #require(HKObjectType.categoryType(forIdentifier: .menstrualFlow))
        let sample = HKCategorySample(type: type, value: Int(value), start: start, end: end, metadata: metadata)

        let read = try #require(HealthSampleMapper.map(sample, as: Self.flow))

        #expect(read.payload.metadata?[HKMetadataKeyMenstrualCycleStart] == (starts ? "1" : "0"))
        #expect(read.payload.metadata?[WriteSampleMetadata.credentialKey] == WriteFixture.credential.uuidString)
    }

    @Test func aSampleTooLargeForItsMetadataKeepsTheCycleStart() throws {
        let metadata = [HKMetadataKeyMenstrualCycleStart: "1", "note": String(repeating: "x", count: 70_000)]
        let payload = SamplePayload(kind: .category, value: 2, metadata: metadata)
        let sample = HealthSample(uuid: UUID(), type: Self.flow, startMicros: 0, endMicros: 0, payload: payload)

        let prepared = try #require(try PreparedSample.make(sample))

        let sent = try JSONDecoder().decode(SamplePayload.self, from: prepared.payload)
        #expect(sent.metadata == [HKMetadataKeyMenstrualCycleStart: "1"])
    }
}
