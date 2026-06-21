// swift-tools-version: 5.9

import PackageDescription

let package = Package(
    name: "WTHTMCMac",
    platforms: [
        .macOS(.v13)
    ],
    products: [
        .executable(name: "WTHTMCMac", targets: ["WTHTMCMac"])
    ],
    targets: [
        .executableTarget(
            name: "WTHTMCMac",
            linkerSettings: [
                .linkedFramework("AppKit"),
                .linkedFramework("ApplicationServices"),
                .linkedFramework("AVFoundation"),
                .linkedFramework("CoreGraphics"),
                .linkedFramework("CryptoKit"),
                .linkedFramework("ImageIO"),
                .linkedFramework("Security"),
                .linkedFramework("UniformTypeIdentifiers")
            ]
        )
    ]
)
