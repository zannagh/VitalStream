import Foundation
import Testing
@testable import VitalStreamKit

/// The departure monitor's name keeps to Core Location's rule, which aborts the app on a name it rejects.
@Suite struct RegionMonitorNameTests {
    @Test func departureNameIsAlphanumericOnly() {
        let name = RegionMonitorName.departure

        #expect(RegionMonitorName.isValid(name))
        #expect(name.unicodeScalars.allSatisfy(CharacterSet.alphanumerics.contains))
    }

    @Test func rejectsTheNamesCoreLocationRejects() {
        #expect(!RegionMonitorName.isValid("me.zannagh.vitalstream.departure"))
        #expect(!RegionMonitorName.isValid("vital-stream"))
        #expect(!RegionMonitorName.isValid("vital stream"))
        #expect(!RegionMonitorName.isValid("_departure"))
        #expect(!RegionMonitorName.isValid(""))
        #expect(!RegionMonitorName.isValid(String(repeating: "a", count: 65)))
    }

    @Test func acceptsTheNamesCoreLocationAccepts() {
        #expect(RegionMonitorName.isValid("departure"))
        #expect(RegionMonitorName.isValid("vitalstream_departure"))
        #expect(RegionMonitorName.isValid(String(repeating: "a", count: 64)))
    }
}
