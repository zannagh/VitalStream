import Foundation
import Testing
@testable import VitalStreamKit

/// Low Power Mode, the battery thresholds and the thermal state.
@Suite struct LocationRulesPowerTests {
    @Test func lowPowerModeFallsBackAtOnce() {
        var harness = RulesHarness()
        harness.wake(for: 60)

        let decision = harness.send(.power(PowerState(isLowPowerMode: true, batteryLevel: 0.9)))

        #expect(decision.mode == .batterySaver)
        #expect(decision.fallback == .lowPowerMode)
        #expect(decision.region == nil)
        #expect(harness.wake(for: 600).mode == .batterySaver)
    }

    @Test func lowBatteryHoldsUntilAboveThirtyPercent() {
        var harness = RulesHarness()
        harness.send(.power(PowerState(batteryLevel: 0.19)))
        #expect(harness.wake(for: 600).fallback == .lowBattery)

        harness.send(.power(PowerState(batteryLevel: 0.25)))
        #expect(harness.wake(for: 600).fallback == .lowBattery)
        harness.send(.power(PowerState(batteryLevel: 0.30)))
        #expect(harness.wake(for: 600).fallback == .lowBattery)

        harness.send(.power(PowerState(batteryLevel: 0.31)))
        #expect(harness.wake(for: 600).mode != .batterySaver)
    }

    @Test func chargingEndsTheLowBatteryHold() {
        var harness = RulesHarness()
        harness.send(.power(PowerState(batteryLevel: 0.1)))
        harness.send(.power(PowerState(batteryLevel: 0.1, isCharging: true)))
        #expect(harness.wake(for: 600).mode != .batterySaver)

        // Unplugged at 25 %: not below 20 %, so it keeps going.
        #expect(harness.send(.power(PowerState(batteryLevel: 0.25))).mode != .batterySaver)
    }

    @Test func anUnknownBatteryLevelChangesNothing() {
        var harness = RulesHarness()
        harness.send(.power(PowerState(batteryLevel: 0.1)))
        #expect(harness.send(.power(PowerState(batteryLevel: nil))).fallback == .lowBattery)
    }

    @Test func seriousThermalStateStopsTheSession() {
        var harness = RulesHarness()
        harness.wake(for: 60)
        #expect(harness.send(.power(PowerState(thermal: .fair))).mode != .batterySaver)

        let decision = harness.send(.power(PowerState(thermal: .serious)))
        #expect(decision.mode == .batterySaver)
        #expect(decision.fallback == .thermal)

        harness.send(.power(PowerState(thermal: .nominal)))
        harness.advance(200)
        #expect(harness.wake(for: 600).mode != .batterySaver)
    }
}
