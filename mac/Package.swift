// swift-tools-version: 5.10
import PackageDescription

let package = Package(
    name: "Darkshot",
    platforms: [.macOS(.v14)], // the first version that can take a single screenshot with ScreenCaptureKit
    targets: [
        .target(name: "DarkshotKit"),
        .executableTarget(name: "Darkshot", dependencies: ["DarkshotKit"]),
        .testTarget(name: "DarkshotKitTests", dependencies: ["DarkshotKit"]),
    ]
)
