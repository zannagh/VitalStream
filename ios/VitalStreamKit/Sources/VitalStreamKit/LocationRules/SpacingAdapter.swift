import Foundation

/// Relaxes a session while its points bunch up. Fixes worse than the usable accuracy are skipped. When the last
/// `window` points lie within max(their accuracy, `minimumSpread`) of each other, it steps down one level; it steps back up only when a point lands more than
/// twice that distance from the bunch's centre, and a new step down needs `window` fresh points, so it cannot flap.
public struct SpacingAdapter: Codable, Equatable, Sendable {
    public static let window = 5
    public static let minimumSpread: Double = 15

    /// Levels stepped down from the rule's own plan.
    public private(set) var steps = 0
    private var points: [LocationFix] = []
    private var anchor: LocationFix?
    private var threshold: Double = 0

    public init() {}

    /// Takes the next point and says whether `steps` changed. `maxSteps` is how far the rule may relax;
    /// `maxAccuracy` is the worst accuracy (m) still used.
    public mutating func observe(_ fix: LocationFix, maxSteps: Int, maxAccuracy: Double) -> Bool {
        guard fix.accuracy >= 0, fix.accuracy <= maxAccuracy else {
            return false
        }
        if steps > 0, let anchor, fix.distance(to: anchor) > 2 * threshold {
            steps -= 1
            self.anchor = steps > 0 ? fix : nil
            points = [fix]
            return true
        }
        points.append(fix)
        if points.count > Self.window {
            points.removeFirst()
        }
        guard steps < maxSteps, points.count == Self.window else {
            return false
        }
        let limit = max(points.map(\.accuracy).max() ?? 0, Self.minimumSpread)
        guard spread(of: points) < limit else {
            return false
        }
        steps += 1
        anchor = centre(of: points)
        threshold = limit
        points = []
        return true
    }

    private func spread(of points: [LocationFix]) -> Double {
        var widest = 0.0
        for (index, point) in points.enumerated() {
            for other in points[(index + 1)...] {
                widest = max(widest, point.distance(to: other))
            }
        }
        return widest
    }

    private func centre(of points: [LocationFix]) -> LocationFix {
        let count = Double(points.count)
        return LocationFix(
            latitude: points.map(\.latitude).reduce(0, +) / count,
            longitude: points.map(\.longitude).reduce(0, +) / count)
    }
}
