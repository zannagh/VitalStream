import Foundation

/// The phone's two calls on the write queue: lease the next items, report one's outcome.
public struct WriteQueueClient: Sendable {
    private struct Leased: Decodable {
        let writes: [QueuedWrite]
    }

    private struct Report: Encodable {
        let outcome: String
        let sampleUuid: UUID?
        let reason: String?
    }

    private let device: any DeviceRequesting

    public init(device: any DeviceRequesting) {
        self.device = device
    }

    /// `GET /sync/v1/writes`: up to 20 items, each leased for five minutes.
    public func fetch() async throws -> [QueuedWrite] {
        let data = try await device.send("sync/v1/writes", method: "GET", body: nil)
        return try JSONDecoder().decode(Leased.self, from: data).writes
    }

    /// `POST /sync/v1/writes/{id}/ack`. The server answers the same report twice with 204; a 404 or 409 means it has
    /// a final answer already, so the report is done either way.
    public func report(_ outcome: WriteOutcome, of id: UUID) async throws {
        let body: Report
        switch outcome {
        case .applied(let sample):
            body = Report(outcome: "applied", sampleUuid: sample, reason: nil)
        case .rejected(let reason):
            body = Report(outcome: "rejected", sampleUuid: nil, reason: reason.rawValue)
        }
        do {
            _ = try await device.send("sync/v1/writes/\(id.uuidString.lowercased())/ack", method: "POST",
                                      body: try JSONEncoder().encode(body))
        } catch APIError.status(404), APIError.status(409) {
            return
        }
    }
}
