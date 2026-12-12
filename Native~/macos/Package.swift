// swift-tools-version: 6.4

import PackageDescription

let package = Package(
    name: "LiboothNative",
    platforms: [
        .macOS(.v12)
    ],
    products: [
        .library(
            name: "LiboothNative",
            type: .dynamic,
            targets: ["LiboothNative"]
        ),
    ],
    targets: [
        .systemLibrary(
            name: "CLiboothNative"
        ),
        .target(
            name: "LiboothNative",
            dependencies: ["CLiboothNative"],
            swiftSettings: [
                .enableUpcomingFeature("ApproachableConcurrency"),
            ],
        ),
        .testTarget(
            name: "LiboothNativeTests",
            dependencies: ["LiboothNative"],
            swiftSettings: [
                .enableUpcomingFeature("ApproachableConcurrency"),
            ],
        ),
    ]
)
