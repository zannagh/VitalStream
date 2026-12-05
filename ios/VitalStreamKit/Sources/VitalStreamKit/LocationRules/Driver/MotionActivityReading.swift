import Foundation

/// Reads the motion coprocessor's history (`CMMotionActivityManager` in the app). Only asked while a preset records
/// more than Battery saver, so the Motion prompt never comes otherwise.
@MainActor
public protocol MotionActivityReading: AnyObject {
    func samples(from start: Date, to end: Date) async -> [MotionSample]
}
