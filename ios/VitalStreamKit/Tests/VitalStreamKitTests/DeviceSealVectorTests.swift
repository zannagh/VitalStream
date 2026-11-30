import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// The `device_seal` block of `test/vectors/vs1/wraps.json` and its `must_fail` cases: payloads sealed to this
/// device open only with the right user, device and item.
struct DeviceSealVectorTests {
    private let vector: JSON
    private let seal: JSON

    init() throws {
        vector = try VectorFile.load("vs1/wraps.json")
        seal = vector["device_seal"]
    }

    @Test func keysAndInfoMatch() throws {
        let device = try Curve25519.KeyAgreement.PrivateKey(rawRepresentation: try seal["device_private_key"].hex)
        #expect(device.publicKey.rawRepresentation == (try seal["device_public_key"].hex))
        let ephemeral = try Curve25519.KeyAgreement.PrivateKey(rawRepresentation: try seal["ephemeral_private_key"].hex)
        #expect(ephemeral.publicKey.rawRepresentation == (try seal["enc"].hex))
        #expect(try context(seal).hpkeInfo() == (try seal["info"].hex))
    }

    @Test func thePayloadOpens() throws {
        let opened = try open(context(seal))
        #expect(opened == Data(try seal["payload_utf8"].string.utf8))
    }

    @Test func mustFailCasesDoNotOpen() throws {
        let cases = try vector["must_fail"].array.filter { try $0["wrap"].string == "device" }
        #expect(cases.count == 3)
        for item in cases {
            let name = try item["name"].string
            let changed = try context(seal, change: item["change"])
            #expect(throws: VS1Error.authenticationFailed, "\(name)") { try open(changed) }
        }
    }

    private func open(_ context: DeviceSealContext) throws -> Data {
        let device = try Curve25519.KeyAgreement.PrivateKey(rawRepresentation: try seal["device_private_key"].hex)
        let sealed = HPKESealed(encapsulatedKey: try seal["enc"].hex, ciphertext: try seal["ciphertext"].hex)
        return try DeviceSeal.open(sealed, deviceKey: device, context: context)
    }

    private func context(_ fields: JSON, change: JSON = JSON(nil)) throws -> DeviceSealContext {
        func pick(_ key: String) throws -> UUID {
            change[key].isNull ? try fields[key].uuid : try change[key].uuid
        }
        return DeviceSealContext(userId: try pick("user_id"), deviceId: try pick("device_id"), itemId: try pick("item_id"))
    }
}
