import NetworkExtension

/// The Wi-Fi network this iPhone is on. The name needs the Access Wi-Fi Information entitlement and location access;
/// without either, `fetchCurrent` gives nothing and the caller falls back to what the path itself says.
enum WifiNetwork {
    static func currentName() async -> String? {
        await NEHotspotNetwork.fetchCurrent()?.ssid
    }
}
