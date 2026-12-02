import Foundation
import HealthKit
import Testing
@testable import VitalStreamKit

/// Blood pressure and food: one record per correlation, with the member samples inside. Synthetic objects only; no
/// health store, so no permission is asked.
struct CorrelationTests {
    private static let pressure = "HKCorrelationTypeIdentifierBloodPressure"
    private static let food = "HKCorrelationTypeIdentifierFood"
    private static let start = Date(timeIntervalSince1970: 1_800_000_000)

    private static func quantity(_ id: HKQuantityTypeIdentifier, _ unit: HKUnit, _ value: Double) -> HKQuantitySample {
        let type = HKQuantityType(id)
        return HKQuantitySample(type: type, quantity: HKQuantity(unit: unit, doubleValue: value), start: start, end: start)
    }

    private static func bloodPressure(_ systolic: Double, _ diastolic: Double) -> HKCorrelation {
        HKCorrelation(
            type: HKCorrelationType(.bloodPressure), start: start, end: start,
            objects: [
                quantity(.bloodPressureSystolic, .millimeterOfMercury(), systolic),
                quantity(.bloodPressureDiastolic, .millimeterOfMercury(), diastolic),
            ])
    }

    @Test func bothCorrelationTypesAreKnownAndReadButNeverRequested() {
        for name in [Self.pressure, Self.food] {
            #expect(HealthTypeCatalog.sampleType(named: name) is HKCorrelationType, Comment(rawValue: name))
            #expect(HealthTypeCatalog.readable[name] != nil, Comment(rawValue: name))
        }
        // HealthKit raises when read access is requested for a correlation: only member types are asked for.
        #expect(!HealthTypeCatalog.requestable().contains { $0 is HKCorrelationType })
        #expect(HealthTypeCatalog.requestable(optedIn: ["routes"]).count == HealthTypeCatalog.readable.count - 2)
        #expect(Set(HealthTypeCatalog.members(of: Self.pressure))
            == ["HKQuantityTypeIdentifierBloodPressureSystolic", "HKQuantityTypeIdentifierBloodPressureDiastolic"])
        #expect(HealthTypeCatalog.members(of: Self.food).contains("HKQuantityTypeIdentifierDietaryEnergyConsumed"))
        #expect(HealthTypeCatalog.members(of: "HKQuantityTypeIdentifierHeartRate").isEmpty)
    }

    @Test func bloodPressureIsOneRecordWithItsTwoMembers() throws {
        let correlation = Self.bloodPressure(120, 80)
        let sample = try #require(HealthSampleMapper.map(correlation, as: Self.pressure))

        #expect(sample.uuid == correlation.uuid && sample.type == Self.pressure)
        #expect(sample.payload.kind == .correlation)
        #expect(sample.payload.value == nil)
        let members = try #require(sample.payload.members)
        #expect(members.count == 2)
        let systolic = try #require(members.first { $0.type == "HKQuantityTypeIdentifierBloodPressureSystolic" })
        #expect((systolic.value, systolic.unit) == (120, "mmHg"))
        let diastolic = try #require(members.first { $0.type == "HKQuantityTypeIdentifierBloodPressureDiastolic" })
        #expect((diastolic.value, diastolic.unit) == (80, "mmHg"))
        #expect(sample.payload.membersOmitted == nil)
    }

    @Test func onlyMembersOfTheCorrelationsOwnGroupAreKept() {
        // HealthKit itself refuses a mixed correlation; the filter is the second line should that ever change.
        let mixed = [
            CorrelationMember(uuid: UUID(), type: "HKQuantityTypeIdentifierBloodPressureSystolic", value: 120, unit: "mmHg"),
            CorrelationMember(uuid: UUID(), type: "HKCategoryTypeIdentifierHeadache", value: 0),
            CorrelationMember(uuid: UUID(), type: "HKQuantityTypeIdentifierDietaryEnergyConsumed", value: 1, unit: "kcal"),
            CorrelationMember(uuid: UUID(), type: "HKQuantityTypeIdentifierUnmapped", value: 1, unit: "count"),
        ]

        #expect(CorrelationMapper.keep(mixed, in: "vitals").map(\.type) == ["HKQuantityTypeIdentifierBloodPressureSystolic"])
        #expect(CorrelationMapper.keep(mixed, in: "nutrition").map(\.type) == ["HKQuantityTypeIdentifierDietaryEnergyConsumed"])
        #expect(CorrelationMapper.keep(mixed, in: nil).isEmpty)
    }

    @Test func membersComeInAFixedOrderSoTheSealedBytesDoNotDependOnSetOrder() throws {
        let sample = try #require(HealthSampleMapper.map(Self.bloodPressure(118, 76), as: Self.pressure))
        let types = try #require(sample.payload.members).map(\.type)
        #expect(types == types.sorted())
    }

    @Test func foodKeepsAtMostTheCapAndSaysHowManyWereLeftOut() throws {
        let ids: [HKQuantityTypeIdentifier] = [
            .dietaryEnergyConsumed, .dietaryProtein, .dietaryCarbohydrates, .dietaryFatTotal, .dietarySugar,
        ]
        let objects = Set(ids.map { Self.quantity($0, $0 == .dietaryEnergyConsumed ? .kilocalorie() : .gram(), 1) })
        let correlation = HKCorrelation(type: HKCorrelationType(.food), start: Self.start, end: Self.start, objects: objects)

        let all = try #require(HealthSampleMapper.map(correlation, as: Self.food))
        #expect(all.payload.members?.count == 5 && all.payload.membersOmitted == nil)

        let capped = try #require(HealthSampleMapper.map(correlation, as: Self.food, memberLimit: 3))
        #expect(capped.payload.members?.count == 3 && capped.payload.membersOmitted == 2)
    }

    @Test func aCorrelationPayloadRoundTripsAndOtherPayloadsStayAsTheyWere() throws {
        let payload = try #require(HealthSampleMapper.map(Self.bloodPressure(120, 80), as: Self.pressure)).payload
        let decoded = try JSONDecoder().decode(SamplePayload.self, from: payload.encoded())
        #expect(decoded == payload)

        let plain = try String(decoding: SamplePayload(kind: .quantity, value: 1, unit: "count").encoded(), as: UTF8.self)
        #expect(!plain.contains("members"))
    }

    @Test func aCorrelationIsUploadedAsASingleSampleOfItsGroup() async throws {
        let fixture = try SyncFixture()
        let sample = try #require(HealthSampleMapper.map(Self.bloodPressure(120, 80), as: Self.pressure))
        let source = FakeHealthSource([Self.pressure: [([sample], [])]])

        let report = try await fixture.engine(source).run()

        #expect(report.uploaded == 1)
        #expect(fixture.server.batches.map(\.group) == ["vitals"])
        #expect(fixture.server.batches.first?.samples.count == 1)
    }

    @Test func aFullFoodRecordStaysUnderWhatTheWebOpens() throws {
        let nutrients = VS1TypeGroups.types.filter { VS1TypeGroups.group(of: $0) == "nutrition" && $0.hasPrefix("HKQuantity") }
        let members = nutrients.prefix(CorrelationMapper.memberLimit).map {
            CorrelationMember(uuid: UUID(), type: $0, value: 123.456789, unit: "mg")
        }
        let payload = SamplePayload(
            kind: .correlation, sourceName: "Synthetic", sourceBundleId: "test.source",
            metadata: ["HKFoodType": "Synthetic meal"], members: members)
        let size = PayloadPadding.paddedLength(for: try payload.encoded().count) + SamplePayloadCipher.tagSize

        // The server's view opens 8 KiB of padded payload; a bigger record is stored but only counted there.
        #expect(nutrients.count == 40, Comment(rawValue: "\(nutrients.count)"))
        #expect(size <= 8 * 1024 + SamplePayloadCipher.tagSize, Comment(rawValue: "\(size)"))
    }

    @Test func aCorrelationIsAskedOnceAllItsMembersAre() {
        #expect(HealthKitInventory.combined([.asked, .asked]) == .asked)
        #expect(HealthKitInventory.combined([.asked, .notAsked]) == .notAsked)
        #expect(HealthKitInventory.combined([.asked, .unknown]) == .unknown)
    }
}
