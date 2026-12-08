import Foundation
import VitalStreamKit

/// The owner's words for what a wake decided about an activity session.
enum SessionCheckText {
    static func explain(_ check: LastSessionCheck) -> String {
        switch check.outcome {
        case .started: "A session started: walk, run or ride seen in the motion history."
        case .running: "A session was already running."
        case .liveUpdatesRefused:
            "A session started, but iOS refused location updates in the background. Check that Location is set to Always."
        case .noMotionData:
            "iOS gave no motion history. Check Motion & Fitness under Privacy & Security."
        case .notMoving: "The latest motion was no walk, run or ride (\(check.motionSamples) motion samples read)."
        case .tooShort: "Moving for \(check.activeSeconds ?? 0) s, not yet long enough to start (1 min, 3 min after a stop)."
        case .lowPowerMode: "Held back by Low Power Mode."
        case .thermal: "Held back because the iPhone is hot."
        case .lowBattery: "Held back by low battery (below 20 %, until above 30 % or charging)."
        case .dailyCap: "Today's minutes for the chosen detail are used up; recording comes back at midnight."
        }
    }
}
