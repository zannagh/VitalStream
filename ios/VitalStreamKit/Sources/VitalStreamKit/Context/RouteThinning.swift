import Foundation

/// Which fixes of a workout route are kept: the rule live track points follow (`LocationRulesDriver`), at the Detailed
/// preset's spacing. A fix is left out while it is both sooner than the spacing's seconds and nearer than its meters to
/// the last kept one. The first and the last fix are always kept. A Watch route has about a fix a second; Detailed
/// keeps about one in ten, so a long workout neither crowds the phone's log nor fills a day's map.
enum RouteThinning {
    /// The spacing of the Detailed preset: 10 s or 15 m.
    static let spacing = LocationPreset.detailed.rule?.spacing ?? TrackingSpacing(seconds: 10, meters: 15)

    /// The indices of the kept rows (`[seconds since start, latitude, longitude, …]`, in time order); rows too short
    /// to read are left out.
    static func kept(_ fixes: [[Double]], spacing: TrackingSpacing = spacing) -> [Int] {
        let readable = fixes.indices.filter { fixes[$0].count >= 5 }
        guard let lastIndex = readable.last else {
            return []
        }
        var kept: [Int] = []
        for index in readable {
            guard let previous = kept.last, index != lastIndex else {
                kept.append(index)
                continue
            }
            let soon = fixes[index][0] - fixes[previous][0] < Double(spacing.seconds)
            let near = fix(fixes[index]).distance(to: fix(fixes[previous])) < Double(spacing.meters)
            if !(soon && near) {
                kept.append(index)
            }
        }
        return kept
    }

    private static func fix(_ row: [Double]) -> LocationFix {
        LocationFix(latitude: row[1], longitude: row[2])
    }
}
