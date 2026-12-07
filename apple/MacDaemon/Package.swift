// swift-tools-version: 5.9
import PackageDescription

let package = Package(
    name: "KeepTomorrowDaemon",
    platforms: [
        .macOS(.v14)
    ],
    products: [
        .library(name: "MacDaemonLib", targets: ["MacDaemonLib"]),
        .executable(name: "KeepTomorrowDaemon", targets: ["KeepTomorrowDaemon"])
    ],
    dependencies: [
        .package(path: "../KeepTomorrowCore")
    ],
    targets: [
        .target(
            name: "MacDaemonLib",
            dependencies: ["KeepTomorrowCore"]
        ),
        .executableTarget(
            name: "KeepTomorrowDaemon",
            dependencies: ["MacDaemonLib", "KeepTomorrowCore"]
        ),
        .testTarget(
            name: "MacDaemonTests",
            dependencies: ["MacDaemonLib", "KeepTomorrowCore"]
        )
    ]
)
