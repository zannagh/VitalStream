/// The system's background task scheduler.
public protocol BackgroundTaskSubmitting: Sendable {
    func submit(_ request: BackgroundSyncRequest) throws
}
