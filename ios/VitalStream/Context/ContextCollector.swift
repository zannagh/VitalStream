import CoreLocation
import Foundation
import Network
import UIKit
import VitalStreamKit

/// Records location points and device events on this iPhone while the owner has them on. Location comes from
/// significant location changes and visit monitoring, plus one fix when the Wi-Fi network changes; a preset beyond
/// Battery saver adds activity sessions (`LocationRulesRunner`), which these wakes start. Charging changes are recorded
/// when the app runs or wakes. Events wait in `ContextEventLog` for the normal sync.
@MainActor
final class ContextCollector: NSObject, CLLocationManagerDelegate {
    private let log: any ContextEventLog
    private let manager = CLLocationManager()
    private var monitor: NWPathMonitor?
    private var lastWifiFix = Date.distantPast
    /// At most one location fix for Wi-Fi joins in this long, so a flapping network cannot trace a path.
    private static let wifiFixInterval: TimeInterval = 600
    private var wifiUp: Bool?
    private var wifiFixPending = false
    private var running = false
    /// Significant changes and visits were started in this process. Each start may hand over the last fix or visit
    /// again, so they start once, and again only after a stop.
    private var locationStarted = false
    private lazy var rules = LocationRulesRunner(log: log, lastLocation: { [weak self] in self?.manager.location })

    init(log: any ContextEventLog) {
        self.log = log
        super.init()
        manager.delegate = self
    }

    var authorization: CLAuthorizationStatus {
        manager.authorizationStatus
    }

    /// Starts or stops recording to match the owner's choice.
    func apply() {
        if ContextSettings.isRecording {
            start()
        } else {
            stop()
        }
    }

    /// When In Use first, when the owner turns the feature on.
    func requestWhenInUse() {
        manager.requestWhenInUseAuthorization()
    }

    /// Always, only when the owner asks for it after turning the feature on: it lets the system start the app for a
    /// location change or a visit.
    func requestAlways() {
        manager.requestAlwaysAuthorization()
    }

    /// Session minutes at high accuracy today, for the diagnostics row.
    var locationMinutesToday: Int {
        rules.minutesToday
    }

    /// The owner picked another preset; Battery saver stops everything it started.
    func locationRulesChanged() {
        rules.settingsChanged()
    }

    /// Everything stops and everything recorded here is forgotten.
    func turnOff() {
        stop()
        rules.turnOff()
        ContextSettings.isEnabled = false
        log.wipe()
        ContextSettings.workoutMarks.reset()
        ContextSecret.forget()
        ContextSettings.lastCharging = nil
    }

    private func start() {
        guard !running else {
            noteCharging()
            return
        }
        running = true
        UIDevice.current.isBatteryMonitoringEnabled = true
        NotificationCenter.default.addObserver(
            self, selector: #selector(batteryChanged), name: UIDevice.batteryStateDidChangeNotification, object: nil)
        // A monitor cannot be started twice or after it was cancelled: every start makes its own.
        let monitor = NWPathMonitor()
        self.monitor = monitor
        monitor.pathUpdateHandler = { [weak self] path in
            let wifi = path.status == .satisfied && path.usesInterfaceType(.wifi)
            let gateway = path.gateways.first.map { "\($0)" }
            Task { @MainActor in await self?.wifiChanged(to: wifi, gateway: gateway) }
        }
        monitor.start(queue: DispatchQueue(label: "me.zannagh.vitalstream.context"))
        startLocation()
        rules.start()
        noteCharging()
    }

    private func stop() {
        // Also when this process never started them: the system keeps monitoring across launches, so an "off" stored
        // just before the app died must still end it.
        manager.stopMonitoringSignificantLocationChanges()
        manager.stopMonitoringVisits()
        locationStarted = false
        // Regions, the live session and the rules' state end here too, also those of an earlier run.
        rules.stop()
        guard running else {
            return
        }
        running = false
        monitor?.cancel()
        monitor = nil
        wifiUp = nil
        NotificationCenter.default.removeObserver(self)
    }

    private func startLocation() {
        guard !locationStarted, [.authorizedAlways, .authorizedWhenInUse].contains(manager.authorizationStatus) else {
            return
        }
        locationStarted = true
        manager.pausesLocationUpdatesAutomatically = true
        // A hundred metres is enough for a place; a Wi-Fi fix asks for no more.
        manager.desiredAccuracy = kCLLocationAccuracyHundredMeters
        manager.startMonitoringSignificantLocationChanges()
        manager.startMonitoringVisits()
    }

    // MARK: device events

    @objc private func batteryChanged() {
        noteCharging()
    }

    private func noteCharging() {
        let charging = [.charging, .full].contains(UIDevice.current.batteryState)
        guard running, ContextSettings.isRecording, UIDevice.current.batteryState != .unknown, ContextSettings.lastCharging != charging else {
            return
        }
        if ContextSettings.lastCharging != nil {
            log.record(ContextEvent(
                time: Date(), device: DeviceEventPayload(event: charging ? .chargingStarted : .chargingStopped)))
        }
        ContextSettings.lastCharging = charging
    }

    private func wifiChanged(to wifi: Bool, gateway: String?) async {
        guard wifiUp != wifi else {
            return
        }
        let first = wifiUp == nil
        wifiUp = wifi
        // The state at start is only a baseline; a change from it is an event.
        guard !first else {
            return
        }
        let network = wifi ? await currentIdentity(gateway: gateway) : nil
        // Recording may have been turned off while the name was being read.
        guard running, ContextSettings.isRecording else {
            return
        }
        log.record(ContextEvent(
            time: Date(),
            device: DeviceEventPayload(
                event: wifi ? .wifiConnected : .wifiDisconnected, network: network?.value, networkIsName: network?.isName)))
        if wifi, [.authorizedAlways, .authorizedWhenInUse].contains(manager.authorizationStatus),
           Date().timeIntervalSince(lastWifiFix) >= Self.wifiFixInterval {
            lastWifiFix = Date()
            wifiFixPending = true
            manager.requestLocation()
        }
    }

    /// The name is read only when the owner turned on recording network names (it needs the Access Wi-Fi Information
    /// entitlement and location access). Otherwise, and when the name cannot be read, the network is the keyed hash of
    /// its gateway address: stable for a network, but coarse, since many home routers share an address.
    private func currentIdentity(gateway: String?) async -> NetworkIdentity? {
        let name = ContextSettings.showsNetworkName ? await WifiNetwork.currentName() : nil
        // Recording may have been turned off while the name was read: no secret is made again after it was erased.
        guard running, ContextSettings.isRecording else {
            return nil
        }
        return NetworkIdentity.make(
            name: name, fallback: gateway, nameAllowed: ContextSettings.showsNetworkName, secret: ContextSecret.load())
    }

    // MARK: location

    nonisolated func locationManager(_ manager: CLLocationManager, didUpdateLocations locations: [CLLocation]) {
        guard let location = locations.last else {
            return
        }
        let (coordinate, accuracy, time) = (location.coordinate, location.horizontalAccuracy, location.timestamp)
        let fix = LocationFix(location)
        Task { @MainActor in
            let source: LocationPayload.Source = wifiFixPending ? .wifiChange : .significantChange
            wifiFixPending = false
            record(coordinate, accuracy: accuracy, at: time, source: source)
            if source == .significantChange, running {
                rules.woke(.significantChange, fix: fix)
            }
        }
    }

    nonisolated func locationManager(_ manager: CLLocationManager, didVisit visit: CLVisit) {
        let arrived = visit.departureDate == .distantFuture
        let coordinate = visit.coordinate
        let accuracy = visit.horizontalAccuracy
        let time = arrived ? visit.arrivalDate : visit.departureDate
        Task { @MainActor in
            record(coordinate, accuracy: accuracy, at: time, source: arrived ? .visitArrival : .visitDeparture)
            if !arrived, running {
                rules.woke(.visitDeparture, fix: LocationFix(latitude: coordinate.latitude, longitude: coordinate.longitude, accuracy: accuracy))
            }
        }
    }

    nonisolated func locationManager(_ manager: CLLocationManager, didFailWithError error: any Error) {}

    nonisolated func locationManagerDidChangeAuthorization(_ manager: CLLocationManager) {
        Task { @MainActor in
            if ContextSettings.isRecording {
                startLocation()
            }
        }
    }

    private func record(_ coordinate: CLLocationCoordinate2D, accuracy: Double, at time: Date, source: LocationPayload.Source) {
        guard running, ContextSettings.isRecording, CLLocationCoordinate2DIsValid(coordinate), accuracy >= 0 else {
            return
        }
        log.record(ContextEvent(
            time: time,
            location: LocationPayload(
                latitude: coordinate.latitude, longitude: coordinate.longitude, accuracyMeters: accuracy, source: source)))
    }
}
