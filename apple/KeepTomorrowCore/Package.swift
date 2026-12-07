// swift-tools-version: 6.0
import PackageDescription

let package = Package(
    name: "KeepTomorrowCore",
    platforms: [
        .iOS(.v17),
        .macOS(.v14),
    ],
    products: [
        .library(name: "KeepTomorrowCore", targets: ["KeepTomorrowCore"]),
    ],
    targets: [
        .target(name: "KeepTomorrowCore"),
        .testTarget(name: "KeepTomorrowCoreTests", dependencies: ["KeepTomorrowCore"]),
    ]
)
