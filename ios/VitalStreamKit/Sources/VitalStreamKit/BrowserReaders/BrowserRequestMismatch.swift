/// Why a scanned request is not shown as approvable: the server's request is not the QR's, or no longer waits.
public enum BrowserRequestMismatch: Error, Equatable, Sendable {
    case notFound
    case notPending
    case otherRequest
    case otherKey
    case otherSecret
}
