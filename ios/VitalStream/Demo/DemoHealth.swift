import VitalStreamKit

/// What the demo may do with Health, given by the screen that opens it: show the read-access sheet, and say per group
/// whether it was asked. Nothing is read for upload, written or sent.
struct DemoHealth {
    let groups: () async -> [HealthGroupSummary]
    let ask: () async -> Void
}
