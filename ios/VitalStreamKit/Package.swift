// swift-tools-version: 6.0
import PackageDescription

// VitalStreamKit: suite VS1 (crypto), and later sync and the write queue. CryptoKit only, no dependencies.
// macOS is listed so `swift test` runs on a Mac without a simulator; the app targets iOS 17.
let package = Package(
    name: "VitalStreamKit",
    platforms: [.iOS(.v17), .macOS(.v14)],
    products: [
        .library(name: "VitalStreamKit", targets: ["VitalStreamKit"]),
    ],
    targets: [
        .target(
            name: "VitalStreamKit",
            resources: [
                .copy("Resources/vs1-type-groups.json"),
                .copy("Resources/vs1-writable-types.json"),
                // EFF large wordlist (CC BY 3.0 US), as the server embeds it.
                .copy("Resources/eff-large-wordlist.txt"),
            ]
        ),
        .testTarget(
            name: "VitalStreamKitTests",
            dependencies: ["VitalStreamKit"]
        ),
    ]
)
