/// The system's background task scheduler.
public protocol BackgroundTaskSubmitting: Sendable {
    func submit(_ request: BackgroundSyncRequest) throws
    /// Withdraws every pending request.
    func cancelAll()
}
