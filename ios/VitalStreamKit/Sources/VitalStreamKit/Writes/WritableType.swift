import Foundation

/// One entry of the phone's allow-list: how a value of the type must look.
public struct WritableType: Equatable, Sendable, Decodable {
    public let kind: String
    public let unit: String?
    public let min: Double?
    public let max: Double?
    public let values: [Int]?
    public let maxDurationSeconds: Int
    /// A create must say whether the sample begins a menstrual cycle; no other type may.
    public let needsCycleStart: Bool?
    /// Raw values that cannot begin a cycle (no flow).
    public let neverStartsCycle: [Int]?

    public var isCategory: Bool {
        kind == "category"
    }

    /// Whether `value` (with `unit` for a quantity) and the span fit this entry.
    func accepts(value: Double, unit given: String?, startUs: Int64, endUs: Int64) -> Bool {
        // Bounded before any arithmetic or Int conversion: a huge signed value must not trap the app.
        guard value.isFinite, abs(value) < 1e9, Self.times.contains(startUs), Self.times.contains(endUs),
              startUs <= endUs, spanAllowed(endUs - startUs)
        else {
            return false
        }
        if isCategory {
            return given == nil && value == value.rounded() && (values ?? []).contains(Int(value))
        }
        guard given == unit, let min, let max else {
            return false
        }
        return value >= min && value <= max
    }

    /// Whether a payload's `cycleStart` fits this entry and an already accepted `value`.
    func accepts(cycleStart: Int?, value: Double) -> Bool {
        guard needsCycleStart == true else {
            return cycleStart == nil
        }
        return switch cycleStart {
        case 0: true
        case 1: !(neverStartsCycle ?? []).contains(Int(value))
        default: false
        }
    }

    /// Microseconds since the epoch, up to the year 2100.
    private static let times: ClosedRange<Int64> = 0...4_102_444_800_000_000

    private func spanAllowed(_ spanUs: Int64) -> Bool {
        spanUs <= Int64(maxDurationSeconds) * 1_000_000
    }
}

/// The writable types, from `vs1-writable-types.json`, a copy of the server's file (a test keeps the two equal).
public enum WritableTypes {
    private struct File: Decodable {
        let types: [String: WritableType]
    }

    public static let all: [String: WritableType] = {
        guard let url = Bundle.module.url(forResource: "vs1-writable-types", withExtension: "json"),
              let data = try? Data(contentsOf: url),
              let file = try? JSONDecoder().decode(File.self, from: data)
        else {
            preconditionFailure("vs1-writable-types.json is missing from the package")
        }
        return file.types
    }()

    public static func entry(for type: String) -> WritableType? {
        all[type]
    }
}
