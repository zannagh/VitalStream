import Foundation

/// What a history retirement signs (`HistoryRetireSignature`).
struct HistoryRetirementTerms: Equatable, Sendable {
    let retirementId: UUID
    let group: String
    let groupEpoch: Int64
    let keyEpoch: Int64
    let count: Int64
    let highWaterSeq: Int64
    let atMs: Int64
}
