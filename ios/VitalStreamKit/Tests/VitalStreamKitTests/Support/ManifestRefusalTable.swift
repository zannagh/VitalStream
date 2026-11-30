import Foundation
@testable import VitalStreamKit

/// The refusal each `fail` check of `test/vectors/vs1/manifest.json` must produce, by check name. The vector says only
/// "fail"; this table pins the rule, so a check refused for the wrong reason fails the test.
enum ManifestRefusalTable {
    static let expected: [String: ManifestRefusal] = [
        "counter more than one day ahead of the clock": .counterAhead,
        "identity key of small order (forged signature)": .malformed,
        "identity key of small order, non-canonical (forged signature)": .malformed,
        "previous identity key of small order (forged cross-signature)": .malformed,
        "previous identity key of small order, non-canonical (forged cross-signature)": .malformed,
        "queue-signing key of small order": .malformed,
        "queue-signing key not canonical": .malformed,
        "group key of low order": .malformed,
        "group key not canonical": .malformed,
        "group key with the top bit set": .malformed,
        "queue-signing key equals the identity key": .malformed,
        "queue-signing key equals the previous identity key": .malformed,
        "for cause without a cross-signature": .malformed,
        "for-cause value 2": .malformed,
        "for-cause flag dropped from a cross-signed rotation": .badCrossSignature,
        "rotation skipping a key epoch": .brokenChain,
        "counter rollback": .rollback,
        "same counter, other content": .rollback,
        "key epoch changed under the same identity key": .rollback,
        "new identity key without cross-signature (reset)": .brokenChain,
        "cross-signature made by the new key": .badCrossSignature,
        "cross-signature for another key epoch": .badCrossSignature,
        "cross-signature for another user": .badCrossSignature,
        "rotation without a higher key epoch": .brokenChain,
        "rotation without a higher counter": .brokenChain,
        "two rotations at once": .brokenChain,
        "flipped signature bit": .badSignature,
        "non-canonical signature (s + L)": .badSignature,
        "pin of another user": .wrongUser,
        "groups out of order": .malformed,
        "unknown group": .malformed,
        "duplicate group": .malformed,
        "group epoch 0": .malformed,
        "previous key without signature": .malformed,
        "trailing byte": .malformed,
        "first use, other identity key": .fingerprintMismatch,
        "first use, queue-signing fingerprint made with the identity role": .fingerprintMismatch,
    ]
}
