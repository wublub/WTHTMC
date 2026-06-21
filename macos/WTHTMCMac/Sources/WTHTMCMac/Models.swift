import AppKit
import CryptoKit
import Foundation
import Security

enum AppIdentity {
    static let name = "WTHTMC"
    static let bundleIdentifier = "com.wthtmc.monitor"
}

enum DeviceInputKind: String, Codable {
    case mouse
    case keyboard
    case other

    var label: String {
        switch self {
        case .mouse:
            return "鼠标"
        case .keyboard:
            return "键盘"
        case .other:
            return "其他"
        }
    }
}

struct MonitoredInputEvent {
    let timestamp: Date
    let kind: DeviceInputKind
    let deviceName: String
    let isIgnored: Bool

    var dispositionLabel: String {
        isIgnored ? "已忽略" : "会触发"
    }
}

final class ConfigStore {
    let directory: URL
    let configPath: URL
    let runtimeStatePath: URL

    init() {
        let appSupport = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask).first
            ?? FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library/Application Support")
        directory = appSupport.appendingPathComponent(AppIdentity.name, isDirectory: true)
        configPath = directory.appendingPathComponent("config.json")
        runtimeStatePath = directory.appendingPathComponent("runtime_state.json")
    }

    func load() -> AppConfig {
        do {
            try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
            guard FileManager.default.fileExists(atPath: configPath.path) else {
                return AppConfig.createDefault()
            }

            let data = try Data(contentsOf: configPath)
            return try JSONDecoder.wthtmc.decode(AppConfig.self, from: data)
        } catch {
            return AppConfig.createDefault()
        }
    }

    func save(_ config: AppConfig) {
        do {
            try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
            let data = try JSONEncoder.wthtmc.encode(config)
            try data.write(to: configPath, options: .atomic)
        } catch {
            NSLog("Failed to save config: \(error)")
        }
    }
}

struct AppConfig: Codable {
    var evidenceRoot: String
    var captureIntervalSeconds: Int
    var ignoredSourceKeys: Set<String>
    var hideToStatusWhenMonitoring: Bool
    var startWithMacOS: Bool
    var useMonitoringSchedule: Bool
    var scheduleStartTime: String
    var scheduleEndTime: String
    var screenScalePercent: Int
    var screenJpegQuality: Double
    var passwordSaltBase64: String?
    var passwordHashBase64: String?
    var passwordIterations: Int

    var hasPassword: Bool {
        !(passwordSaltBase64 ?? "").isEmpty && !(passwordHashBase64 ?? "").isEmpty
    }

    static func createDefault() -> AppConfig {
        let pictures = FileManager.default.urls(for: .picturesDirectory, in: .userDomainMask).first
            ?? FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Pictures")
        return AppConfig(
            evidenceRoot: pictures.appendingPathComponent(AppIdentity.name, isDirectory: true).path,
            captureIntervalSeconds: 5,
            ignoredSourceKeys: [],
            hideToStatusWhenMonitoring: true,
            startWithMacOS: false,
            useMonitoringSchedule: false,
            scheduleStartTime: "22:00",
            scheduleEndTime: "07:00",
            screenScalePercent: 50,
            screenJpegQuality: 0.45,
            passwordSaltBase64: nil,
            passwordHashBase64: nil,
            passwordIterations: 150_000
        )
    }

    mutating func setPassword(_ password: String) {
        let salt = PasswordHasher.randomBytes(count: 16)
        let hash = PasswordHasher.pbkdf2SHA256(
            password: password,
            salt: salt,
            iterations: passwordIterations,
            keyByteCount: 32
        )
        passwordSaltBase64 = salt.base64EncodedString()
        passwordHashBase64 = hash.base64EncodedString()
    }

    func verifyPassword(_ password: String) -> Bool {
        guard
            let saltBase64 = passwordSaltBase64,
            let hashBase64 = passwordHashBase64,
            let salt = Data(base64Encoded: saltBase64),
            let expected = Data(base64Encoded: hashBase64)
        else {
            return false
        }

        let actual = PasswordHasher.pbkdf2SHA256(
            password: password,
            salt: salt,
            iterations: passwordIterations,
            keyByteCount: expected.count
        )
        return PasswordHasher.constantTimeEquals(actual, expected)
    }

    func normalizeSourceKey(_ source: String) -> String {
        source.trimmingCharacters(in: .whitespacesAndNewlines).uppercased()
    }

    func shouldIgnoreInput(sourceName: String) -> Bool {
        ignoredSourceKeys.contains(normalizeSourceKey(sourceName))
    }
}

final class RuntimeStateStore {
    private let path: URL

    init(path: URL) {
        self.path = path
    }

    func load() -> RuntimeState {
        do {
            guard FileManager.default.fileExists(atPath: path.path) else {
                return RuntimeState()
            }

            let data = try Data(contentsOf: path)
            return try JSONDecoder.wthtmc.decode(RuntimeState.self, from: data)
        } catch {
            return RuntimeState()
        }
    }

    func markMonitoringStarted(reason: String) {
        let now = Date()
        save(RuntimeState(
            monitoringActive: true,
            lastStartReason: reason,
            lastStopReason: nil,
            lastStartedAt: now,
            lastHeartbeatAt: now,
            lastStoppedAt: nil,
            unexpectedExitHandledAt: nil
        ))
    }

    func markHeartbeat() {
        var state = load()
        guard state.monitoringActive else {
            return
        }

        state.lastHeartbeatAt = Date()
        save(state)
    }

    func markMonitoringStopped(reason: String) {
        var state = load()
        state.monitoringActive = false
        state.lastStopReason = reason
        state.lastStoppedAt = Date()
        save(state)
    }

    func markUnexpectedExitHandled() {
        var state = load()
        state.monitoringActive = false
        state.unexpectedExitHandledAt = Date()
        save(state)
    }

    private func save(_ state: RuntimeState) {
        do {
            let directory = path.deletingLastPathComponent()
            try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
            let data = try JSONEncoder.wthtmc.encode(state)
            try data.write(to: path, options: .atomic)
        } catch {
            NSLog("Failed to save runtime state: \(error)")
        }
    }
}

struct RuntimeState: Codable {
    var monitoringActive: Bool = false
    var lastStartReason: String?
    var lastStopReason: String?
    var lastStartedAt: Date?
    var lastHeartbeatAt: Date?
    var lastStoppedAt: Date?
    var unexpectedExitHandledAt: Date?
}

enum PasswordHasher {
    static func randomBytes(count: Int) -> Data {
        var bytes = [UInt8](repeating: 0, count: count)
        let result = SecRandomCopyBytes(kSecRandomDefault, bytes.count, &bytes)
        if result != errSecSuccess {
            for index in bytes.indices {
                bytes[index] = UInt8.random(in: UInt8.min...UInt8.max)
            }
        }

        return Data(bytes)
    }

    static func pbkdf2SHA256(password: String, salt: Data, iterations: Int, keyByteCount: Int) -> Data {
        let key = SymmetricKey(data: Data(password.utf8))
        var derived = Data()
        var blockIndex: UInt32 = 1
        let rounds = max(1, iterations)

        while derived.count < keyByteCount {
            var blockSalt = salt
            blockSalt.append(UInt8((blockIndex >> 24) & 0xff))
            blockSalt.append(UInt8((blockIndex >> 16) & 0xff))
            blockSalt.append(UInt8((blockIndex >> 8) & 0xff))
            blockSalt.append(UInt8(blockIndex & 0xff))

            var u = Data(HMAC<SHA256>.authenticationCode(for: blockSalt, using: key))
            var t = u
            if rounds > 1 {
                for _ in 2...rounds {
                    u = Data(HMAC<SHA256>.authenticationCode(for: u, using: key))
                    for index in t.indices {
                        t[index] ^= u[index]
                    }
                }
            }

            derived.append(t)
            blockIndex += 1
        }

        return Data(derived.prefix(keyByteCount))
    }

    static func constantTimeEquals(_ lhs: Data, _ rhs: Data) -> Bool {
        guard lhs.count == rhs.count else {
            return false
        }

        var diff: UInt8 = 0
        for index in lhs.indices {
            diff |= lhs[index] ^ rhs[index]
        }
        return diff == 0
    }
}

extension JSONEncoder {
    static var wthtmc: JSONEncoder {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        encoder.dateEncodingStrategy = .iso8601
        return encoder
    }
}

extension JSONDecoder {
    static var wthtmc: JSONDecoder {
        let decoder = JSONDecoder()
        decoder.dateDecodingStrategy = .iso8601
        return decoder
    }
}

extension DateFormatter {
    static let eventTime: DateFormatter = {
        let formatter = DateFormatter()
        formatter.dateFormat = "HH:mm:ss.SSS"
        return formatter
    }()

    static let fileStamp: DateFormatter = {
        let formatter = DateFormatter()
        formatter.dateFormat = "yyyyMMdd_HHmmss"
        return formatter
    }()

    static let logStamp: DateFormatter = {
        let formatter = DateFormatter()
        formatter.dateFormat = "yyyy-MM-dd HH:mm:ss"
        return formatter
    }()
}
