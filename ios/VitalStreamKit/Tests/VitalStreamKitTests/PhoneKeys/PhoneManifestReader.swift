import Foundation

@testable import VitalStreamKit

/// Reads pins and lists from the phone-manifest vectors.
enum PhoneManifestReader {
    static func oldPin(_ json: JSON) throws -> ManifestPin {
        ManifestPin(userId: try json["user_id"].uuid, identityKey: try json["identity_public_key"].hex,
                    keyEpoch: try json["key_epoch"].int64, counter: try json["counter"].int64,
                    manifestHash: try json["manifest_hash"].hex)
    }

    static func pin(_ json: JSON) throws -> PhoneManifestPin {
        PhoneManifestPin(userId: try json["user_id"].uuid, identityKey: try json["identity_public_key"].hex,
                         keyEpoch: try json["key_epoch"].int64, counter: try json["counter"].int64,
                         signedAtMs: try json["signed_at_ms"].int64, manifestHash: try json["manifest_hash"].hex,
                         phone: try phone(json["phone"]),
                         groups: try json["groups"].array.map { mark in
                             GroupKeyMark(group: try mark["group"].string, groupEpoch: try mark["group_epoch"].int64,
                                          publicKey: try mark["public_key"].hex, keyEpoch: try mark["key_epoch"].int64)
                         },
                         listed: try groups(json["listed"]),
                         grants: try grants(json["grants"]),
                         recent: try json["recent"].array.map { time in
                             ManifestTime(counter: try time["counter"].int64, signedAtMs: try time["signed_at_ms"].int64)
                         },
                         usedKeys: Set(try json["used_keys"].array.map { try $0.hex }))
    }

    static func phone(_ json: JSON) throws -> ManifestPhone {
        ManifestPhone(phoneId: try json["phone_id"].uuid, sealingKey: try json["sealing_key"].hex,
                      uploadKey: try json["upload_key"].hex)
    }

    static func groups(_ json: JSON) throws -> [ManifestGroupKey] {
        try json.array.map { group in
            ManifestGroupKey(group: try group["group"].string, groupEpoch: try group["group_epoch"].int64,
                             publicKey: try group["public_key"].hex)
        }
    }

    static func grants(_ json: JSON) throws -> [ManifestGrant] {
        try json.array.map { ManifestGrant(grantId: try $0["grant_id"].uuid, hash: try $0["hash"].hex) }
    }

    static func firstUse(_ json: JSON) throws -> PhoneManifestFirstUse {
        PhoneManifestFirstUse(userId: try json["user_id"].uuid, identityFingerprint: try json["identity_fingerprint"].hex,
                              minKeyEpoch: try json["min_key_epoch"].int64, minCounter: try json["min_counter"].int64)
    }
}
