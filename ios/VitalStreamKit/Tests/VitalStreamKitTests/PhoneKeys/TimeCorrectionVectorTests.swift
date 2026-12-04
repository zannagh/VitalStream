import CryptoKit
import Foundation

import Testing
@testable import VitalStreamKit

/// `test/vectors/vs1/time-correction.json`, shared with the server.
struct TimeCorrectionVectorTests {
    private let vector: JSON
    private let now: Date

    init() throws {
        vector = try VectorFile.load("vs1/time-correction.json")
        now = Date(timeIntervalSince1970: TimeInterval(try vector["now_unix"].int64))
    }

    @Test func runsAreHeldForTheOwnerOrRefused() throws {
        let checks = try vector["checks"].array
        #expect(checks.count == 71)
        for check in checks {
            let name = try check["name"].string
            let expect = try check["expect"].string
            if expect == "confirm" {
                try expectReviewed(check, try run(check, now: now), name)
            } else {
                let refusal = try #require(PhoneManifestRefusal(rawValue: expect), "\(name)")
                #expect(throws: refusal, "\(name)") { try run(check, now: now) }
            }
        }
    }

    @Test func aDeviceWhoseClockIsStillWrongDecidesTheSame() throws {
        for check in try vector["checks"].array where try check["expect"].string == "confirm" {
            try expectReviewed(check, try run(check, now: now.addingTimeInterval(3650 * 86_400)), try check["name"].string)
        }
    }

    @Test func aCorrectionIsNeverAcceptedByAnOrdinaryCheck() throws {
        let entries = try vector["ordinary"].array
        #expect(entries.count == 2)
        for entry in entries {
            let signed = try entry["signed"].hex
            let first = entry["first_use"]
            let name = try entry["name"].string
            #expect(throws: PhoneManifestRefusal.badCorrection, "\(name)") {
                if !first.isNull {
                    _ = try PhoneManifestVerifier.verifyFirstUse(signed, try PhoneManifestReader.firstUse(first), now: now)
                } else {
                    _ = try PhoneManifestVerifier.verify(signed, against: try PhoneManifestReader.pin(entry["pin"]), now: now)
                }
            }
        }
    }

    @Test func aDeviceThatPinnedTheFutureManifestsIsAskedTheSameQuestion() throws {
        let checks = try vector["checks"].array
        for pair in try vector["same_question"].array {
            let names = try pair.array.map { try $0.string }
            let found = try names.map { name in try #require(try checks.first { try $0["name"].string == name }) }
            let correct = try run(found[0], now: now)
            let pinned = try run(found[1], now: now)
            #expect(correct.steps == pinned.steps, "\(names)")
            #expect(correct.lastGoodAtMs == pinned.lastGoodAtMs, "\(names)")
        }
    }

    @Test func signingTimeIsDecidedAsPublished() throws {
        let entries = try vector["signing_time"].array
        #expect(entries.count == 21)
        for entry in entries {
            let name = try entry["name"].string
            let at = try optional(entry["at_ms"])
            let reasons = try entry["reasons"].array.map { try #require(SigningTimeReason(rawValue: try $0.string)) }
            let expected: SigningTime = switch try entry["expect"].string {
            case "sign": .sign(atMs: try #require(at))
            case "ask": .ask(atMs: try #require(at), reasons)
            case "repair": .repair
            default: .unusable
            }
            let decided = SigningTime.decide(nowMs: try entry["now_ms"].int64, serverMs: try optional(entry["server_ms"]),
                                             lastMs: try optional(entry["last_ms"]))
            #expect(decided == expected, "\(name)")
        }
    }

    private func expectReviewed(_ check: JSON, _ result: PhoneManifestCorrection, _ name: String) throws {
        let review = check["review"]
        #expect(result.pendingPin.confirmedByOwner() == (try PhoneManifestReader.pin(check["next_pin"])), "\(name)")
        #expect(result.lastGoodAtMs == (try optional(review["last_good_ms"])), "\(name)")
        let steps = try review["steps"].array.map(PhoneManifestReader.step)
        #expect(result.steps == steps, "\(name)")
    }

    /// The phone right after a future-dated handover, its clock more than a day before the old manifest's counter: the
    /// correction is dated at the handover floor, not at the clock, so every device that took the handover accepts it.
    @Test func aCorrectionRightAfterAHandoverKeepsTheFloor() throws {
        let check = try #require(try vector["checks"].array.first {
            try $0["name"].string == "future handover corrected to a day before the old counter"
        })
        let old = check["v1_pin"]
        let oldPin = try PhoneManifestReader.oldPin(old)
        let handover = try check["run"].array[0].hex
        let base = PhoneManifestBase.serverKeys(signed: try old["signed"].hex, pin: oldPin)
        let slots = FakeManifestSlots([oldPin.userId: PhoneManifestSlot(base: base, unconfirmed: [handover])])
        let identity = try Curve25519.Signing.PrivateKey(rawRepresentation: Data((0x10...0x2F).map { UInt8($0) }))
        let floorMs = oldPin.counter - PhoneManifestCorrections.leadMs
        let slow = Date(timeIntervalSince1970: TimeInterval(floorMs) / 1000 - 12 * 3600)
        let run = try TimeAnswering.answering(slow, server: slow) { clock in
            try PhoneManifestSigner.correctTime(userId: oldPin.userId, identityKey: identity, slots: slots, clock: clock)
        }
        #expect(try SignedPhoneManifest(parsing: run[1]).manifest.signedAtMs == floorMs)
        let accepted = try PhoneManifestCorrections.verifyHandover(run, oldSigned: try old["signed"].hex, oldPin: oldPin, now: slow)
        #expect(accepted.steps.count == 2)
    }

    private func run(_ check: JSON, now: Date) throws -> PhoneManifestCorrection {
        let run = try check["run"].array.map { try $0.hex }
        if !check["first_use"].isNull {
            return try PhoneManifestCorrections.verifyFirstUse(run, try PhoneManifestReader.firstUse(check["first_use"]), now: now)
        }
        let old = check["v1_pin"]
        if !old.isNull {
            return try PhoneManifestCorrections.verifyHandover(run, oldSigned: try old["signed"].hex,
                                                               oldPin: try PhoneManifestReader.oldPin(old), now: now)
        }
        return try PhoneManifestCorrections.verify(run, against: try PhoneManifestReader.pin(check["pin"]), now: now)
    }

    private func optional(_ json: JSON) throws -> Int64? {
        try json.string.isEmpty ? nil : json.int64
    }
}
