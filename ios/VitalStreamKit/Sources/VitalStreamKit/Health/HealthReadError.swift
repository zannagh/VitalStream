import HealthKit

/// Why Health gave no answer for a type, in words for the diagnostics screen. Never carries health values.
enum HealthReadError {
    static let notAsked = "VitalStream has not asked for access to this type yet."

    static func text(_ error: any Error) -> String {
        switch error {
        case let stop as SyncStop:
            stop.explanation
        case let error as HKError where error.code == .errorAuthorizationNotDetermined:
            notAsked
        case let error as HKError where error.code == .errorDatabaseInaccessible:
            SyncStop.healthLocked.explanation
        case let error as HKError:
            "Health refused the read (error \(error.code.rawValue))."
        default:
            "Health could not be read."
        }
    }
}
