import HealthKit
import VitalStreamKit

/// Writes confirmed items to HealthKit. Write permission is asked for one type at a time, when an item of that type
/// has just been confirmed, and never for a type no confirmed item needs.
struct HealthKitWriter: WriteApplying {
    static let consumerKey = "VitalStreamConsumer"
    static let credentialKey = "VitalStreamCredential"

    let store: HKHealthStore

    func apply(_ write: VerifiedWrite, wasApplied: @Sendable (UUID) -> Bool) async throws -> UUID {
        guard let type = HealthTypeCatalog.sampleType(named: write.type) else {
            throw WriteRejection.failed
        }
        guard HKHealthStore.isHealthDataAvailable() else {
            throw WriteRejection.unavailable
        }
        try await requireShareAccess(to: type)
        switch write.action {
        case .create(let value, let unit, let start, let end):
            let sample = try Self.sample(of: type, write: write, value: value, unit: unit, start: start, end: end)
            do {
                try await store.save(sample)
            } catch {
                throw Self.rejection(for: error)
            }
            return sample.uuid
        case .delete(let target):
            return try await delete(target, of: type, for: write, wasApplied: wasApplied)
        }
    }

    /// Health locked or not reachable now is worth another try; anything else is a failed write.
    private static func rejection(for error: any Error) -> WriteRejection {
        let code = (error as? HKError)?.code
        return code == .errorDatabaseInaccessible || code == .errorHealthDataUnavailable ? .unavailable : .failed
    }

    /// Asks only if the owner was never asked for this type; a refusal in Settings shows as not authorized.
    private func requireShareAccess(to type: HKSampleType) async throws {
        if store.authorizationStatus(for: type) == .notDetermined {
            try? await HealthAuthorization(store: store).requestShare([type])
        }
        guard store.authorizationStatus(for: type) == .sharingAuthorized else {
            throw WriteRejection.failed
        }
    }

    private static func sample(
        of type: HKSampleType, write: VerifiedWrite, value: Double, unit: String?, start: Date, end: Date
    ) throws -> HKSample {
        let metadata: [String: Any] = [
            HKMetadataKeySyncIdentifier: write.id.uuidString,
            HKMetadataKeySyncVersion: 1,
            consumerKey: write.consumer,
            credentialKey: write.credentialId.uuidString,
        ]
        if let type = type as? HKQuantityType, let unit {
            guard let unit = HealthUnits.unit(unit, for: type) else {
                throw WriteRejection.failed
            }
            let quantity = HKQuantity(unit: unit, doubleValue: value)
            return HKQuantitySample(type: type, quantity: quantity, start: start, end: end, metadata: metadata)
        }
        if let type = type as? HKCategoryType {
            return HKCategorySample(type: type, value: Int(value), start: start, end: end, metadata: metadata)
        }
        throw WriteRejection.failed
    }

    /// Removes the sample only if it carries this credential's id and a write id this app applied.
    private func delete(
        _ target: UUID, of type: HKSampleType, for write: VerifiedWrite, wasApplied: @Sendable (UUID) -> Bool
    ) async throws -> UUID {
        let samples = try await store.samples(of: type, uuid: target)
        guard let sample = samples.first,
              sample.metadata?[Self.credentialKey] as? String == write.credentialId.uuidString,
              let sync = (sample.metadata?[HKMetadataKeySyncIdentifier] as? String).flatMap(UUID.init(uuidString:)),
              wasApplied(sync)
        else {
            throw WriteRejection.targetMismatch
        }
        do {
            try await store.delete(sample)
        } catch {
            throw Self.rejection(for: error)
        }
        return target
    }
}

private extension HKHealthStore {
    func samples(of type: HKSampleType, uuid: UUID) async throws -> [HKSample] {
        let descriptor = HKSampleQueryDescriptor(
            predicates: [.sample(type: type, predicate: HKQuery.predicateForObject(with: uuid))], sortDescriptors: [],
            limit: 1)
        do {
            return try await Deadline.run(
                within: HealthLimits.query, error: HKError(.errorDatabaseInaccessible)
            ) { [self] in try await descriptor.result(for: self) }
        } catch {
            let code = (error as? HKError)?.code
            throw code == .errorDatabaseInaccessible ? WriteRejection.unavailable : WriteRejection.failed
        }
    }
}
