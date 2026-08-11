// swift-tools-version: 6.0
import PackageDescription

let package = Package(
    name: "inputleapultimate",
    defaultLocalization: "en",
    platforms: [
        .macOS(.v13)
    ],
    products: [
        .library(name: "InputLeapProtocol", targets: ["InputLeapProtocol"]),
        .library(name: "InputLeapPlatform", targets: ["InputLeapPlatform"]),
        .library(name: "InputLeapCore", targets: ["InputLeapCore"]),
        .executable(name: "inputleap-cli", targets: ["inputleap-cli"]),
        .executable(name: "InputLeapApp", targets: ["InputLeapApp"])
    ],
    targets: [
        .target(
            name: "InputLeapProtocol",
            dependencies: []
        ),
        .target(
            name: "InputLeapPlatform",
            dependencies: [],
            linkerSettings: [
                .linkedFramework("AppKit"),
                .linkedFramework("CoreGraphics"),
                .linkedFramework("Carbon"),
                .linkedFramework("IOKit")
            ]
        ),
        .target(
            name: "InputLeapCore",
            dependencies: [
                "InputLeapProtocol",
                "InputLeapPlatform"
            ],
            linkerSettings: [
                .linkedFramework("Network")
            ]
        ),
        .executableTarget(
            name: "inputleap-cli",
            dependencies: [
                "InputLeapCore"
            ]
        ),
        .executableTarget(
            name: "InputLeapApp",
            dependencies: [
                "InputLeapCore",
                "InputLeapPlatform"
            ],
            resources: [
                .process("Resources")
            ]
        ),
        .testTarget(
            name: "InputLeapTests",
            dependencies: [
                "InputLeapProtocol",
                "InputLeapPlatform",
                "InputLeapCore",
                "InputLeapApp"
            ]
        )
    ]
)
