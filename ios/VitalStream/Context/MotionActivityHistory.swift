import CoreMotion
import Foundation
import VitalStreamKit

/// The motion coprocessor's history. Asked only while a preset records more than Battery saver; the values only decide
/// when to record and never leave this iPhone (only the kind of a track point is sealed with it).
@MainActor
final class MotionActivityHistory: MotionActivityReading {
    private let manager = CMMotionActivityManager()

    func samples(from start: Date, to end: Date) async -> [MotionSample] {
        guard CMMotionActivityManager.isActivityAvailable() else {
            return []
        }
        return await withCheckedContinuation { continuation in
            manager.queryActivityStarting(from: start, to: end, to: .main) { activities, _ in
                continuation.resume(returning: (activities ?? []).map(Self.sample))
            }
        }
    }

    private nonisolated static func sample(_ activity: CMMotionActivity) -> MotionSample {
        let kind: MotionKind = activity.running ? .running
            : activity.cycling ? .cycling
            : activity.walking ? .walking
            : activity.automotive ? .driving
            : activity.stationary ? .stationary : .unknown
        let confidence: MotionConfidence = switch activity.confidence {
        case .high: .high
        case .medium: .medium
        default: .low
        }
        return MotionSample(kind: kind, confidence: confidence, start: activity.startDate)
    }
}
