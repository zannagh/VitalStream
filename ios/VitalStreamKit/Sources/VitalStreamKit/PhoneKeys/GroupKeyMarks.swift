import Foundation

/// The newest key seen for each group. Group keys only move forward: a higher epoch always means a new key.
enum GroupKeyMarks {
    /// Checks `listed` against `marks` and returns the new marks, by name.
    static func advance(_ marks: [ManifestGroupKey], with listed: [ManifestGroupKey], mustBeNew: Bool) throws -> [ManifestGroupKey] {
        var next: [String: ManifestGroupKey] = [:]
        for mark in marks {
            next[mark.group] = mark
        }
        for group in listed {
            if let mark = next[group.group], !follows(mark, group, mustBeNew: mustBeNew) {
                throw PhoneManifestRefusal.groupRollback
            }
            next[group.group] = group
        }
        return next.values.sorted { $0.group.utf8.lexicographicallyPrecedes($1.group.utf8) }
    }

    private static func follows(_ mark: ManifestGroupKey, _ listed: ManifestGroupKey, mustBeNew: Bool) -> Bool {
        let sameKey = mark.publicKey == listed.publicKey
        return listed.groupEpoch == mark.groupEpoch
            ? sameKey && !mustBeNew
            : listed.groupEpoch > mark.groupEpoch && !sameKey
    }
}
