import Foundation

/// Turns what a device request throws into a `SyncStop`.
enum SyncErrors {
    static func mapping<Value>(_ body: () async throws -> Value) async throws -> Value {
        do {
            return try await body()
        } catch {
            throw stop(for: error)
        }
    }

    /// As `mapping`, for the request of the account's key list: a 4xx there is no refused upload.
    static func mappingKeyList<Value>(_ body: () async throws -> Value) async throws -> Value {
        do {
            return try await mapping(body)
        } catch SyncStop.batchRefused(let status) {
            throw SyncStop.keyListRefused(status)
        }
    }

    static func stop(for error: any Error) -> any Error {
        switch error {
        case DeviceSessionError.notPaired: SyncStop.notPaired
        case DeviceSessionError.unpaired, APIError.unauthorized: SyncStop.unpaired
        case DeviceSessionError.conflict, APIError.status(409): SyncStop.conflict
        case APIError.status(403): SyncStop.notAllowed
        case APIError.status(423): SyncStop.contextOff
        case APIError.status(413): SyncStop.storageFull
        case APIError.status(let status) where status >= 500: SyncStop.serverError(status)
        case APIError.status(let status): SyncStop.batchRefused(status)
        case APIError.retryLater: SyncStop.serverBusy
        case APIError.unvouched: SyncStop.unvouched
        case APIError.notHTTP: SyncStop.tryLater
        case URLError.cancelled: CancellationError()
        case URLError.timedOut: SyncStop.serverTimedOut
        case is URLError: SyncStop.offline
        case is CredentialStoreError: SyncStop.storageUnavailable
        default: error
        }
    }
}
