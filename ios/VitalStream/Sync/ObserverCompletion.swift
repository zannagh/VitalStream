/// HealthKit's completion handler, carried to the task that finishes the work. HealthKit allows any thread.
struct ObserverCompletion: @unchecked Sendable {
    private let handler: () -> Void

    init(_ handler: @escaping () -> Void) {
        self.handler = handler
    }

    func call() {
        handler()
    }
}
