/// What the app can be in the middle of. Names of steps only: no type names, no health values.
public enum CrashPhase: String, Codable, Sendable {
    case launch = "Starting the app"
    case manifest = "Checking the server's keys"
    case deferredSeries = "Reading waiting series again"
    case recent = "Syncing recent data"
    case history = "Syncing history"
    case writes = "Checking for writes"
    case summaries = "Writing hourly summaries"
    case permissions = "Asking Health for access"
    case settings = "Reading Health status for Settings"
    case diagnostics = "Reading Health for Sync diagnostics"
}
