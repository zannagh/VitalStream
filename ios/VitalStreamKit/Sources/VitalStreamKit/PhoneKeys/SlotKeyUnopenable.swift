import Foundation

/// The Secure Enclave could not open or decode the slot key's wrapped form: the only failure the never-opens rule counts
/// (`SlotKeyFailures`). Callers never see it; it becomes `slotKeyUnavailable` or `slotKeyLost`.
struct SlotKeyUnopenable: Error, Equatable {}
