// swift-tools-version:5.10
import PackageDescription

let package = Package(
    name: "MudiBar",
    platforms: [.macOS(.v14)],
    targets: [
        .executableTarget(
            name: "MudiBar",
            path: "Sources/MudiBar",
            swiftSettings: [.unsafeFlags(["-Onone"], .when(configuration: .debug))]
        ),
        .testTarget(name: "MudiBarTests", dependencies: ["MudiBar"], path: "Tests/MudiBarTests"),
    ]
)
