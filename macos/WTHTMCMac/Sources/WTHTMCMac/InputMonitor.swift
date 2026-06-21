import ApplicationServices
import AppKit
import Foundation

enum InputMonitorError: LocalizedError {
    case missingAccessibilityPermission
    case failedToCreateEventTap

    var errorDescription: String? {
        switch self {
        case .missingAccessibilityPermission:
            return "需要在系统设置里允许 WTHTMC 使用辅助功能权限。"
        case .failedToCreateEventTap:
            return "无法创建 macOS 全局键鼠监听。"
        }
    }
}

final class InputMonitor {
    var onInput: ((MonitoredInputEvent) -> Void)?

    private var eventTap: CFMachPort?
    private var runLoopSource: CFRunLoopSource?

    var isRunning: Bool {
        eventTap != nil
    }

    func start() throws {
        if isRunning {
            return
        }

        guard PermissionHelper.isAccessibilityTrusted(prompt: true) else {
            throw InputMonitorError.missingAccessibilityPermission
        }

        let events: [CGEventType] = [
            .keyDown,
            .flagsChanged,
            .leftMouseDown,
            .rightMouseDown,
            .otherMouseDown,
            .leftMouseDragged,
            .rightMouseDragged,
            .otherMouseDragged,
            .mouseMoved,
            .scrollWheel
        ]
        let mask = events.reduce(CGEventMask(0)) { partial, eventType in
            partial | (CGEventMask(1) << CGEventMask(eventType.rawValue))
        }

        let callback: CGEventTapCallBack = { _, type, event, refcon in
            guard let refcon else {
                return Unmanaged.passUnretained(event)
            }

            let monitor = Unmanaged<InputMonitor>.fromOpaque(refcon).takeUnretainedValue()
            monitor.handle(type: type, event: event)
            return Unmanaged.passUnretained(event)
        }

        guard let tap = CGEvent.tapCreate(
            tap: .cgSessionEventTap,
            place: .headInsertEventTap,
            options: .listenOnly,
            eventsOfInterest: mask,
            callback: callback,
            userInfo: Unmanaged.passUnretained(self).toOpaque()
        ) else {
            throw InputMonitorError.failedToCreateEventTap
        }

        guard let source = CFMachPortCreateRunLoopSource(kCFAllocatorDefault, tap, 0) else {
            CFMachPortInvalidate(tap)
            throw InputMonitorError.failedToCreateEventTap
        }

        eventTap = tap
        runLoopSource = source
        CFRunLoopAddSource(CFRunLoopGetMain(), source, .commonModes)
        CGEvent.tapEnable(tap: tap, enable: true)
    }

    func stop() {
        if let tap = eventTap {
            CGEvent.tapEnable(tap: tap, enable: false)
            CFMachPortInvalidate(tap)
        }
        if let source = runLoopSource {
            CFRunLoopRemoveSource(CFRunLoopGetMain(), source, .commonModes)
        }
        eventTap = nil
        runLoopSource = nil
    }

    private func handle(type: CGEventType, event: CGEvent) {
        if type == .tapDisabledByTimeout || type == .tapDisabledByUserInput {
            if let tap = eventTap {
                CGEvent.tapEnable(tap: tap, enable: true)
            }
            return
        }

        let kind: DeviceInputKind
        switch type {
        case .keyDown, .flagsChanged:
            kind = .keyboard
        case .leftMouseDown, .rightMouseDown, .otherMouseDown,
             .leftMouseDragged, .rightMouseDragged, .otherMouseDragged,
             .mouseMoved, .scrollWheel:
            kind = .mouse
        default:
            kind = .other
        }

        let sourceName = Self.sourceName(for: event)
        let input = MonitoredInputEvent(
            timestamp: Date(),
            kind: kind,
            deviceName: sourceName,
            isIgnored: false
        )
        DispatchQueue.main.async { [weak self] in
            self?.onInput?(input)
        }
    }

    private static func sourceName(for event: CGEvent) -> String {
        let pid = event.getIntegerValueField(.eventSourceUnixProcessID)
        if pid > 0,
           let app = NSRunningApplication(processIdentifier: pid_t(pid)),
           let name = app.localizedName,
           !name.isEmpty {
            return "\(name) pid=\(pid)"
        }

        let stateID = event.getIntegerValueField(.eventSourceStateID)
        return "macOS input source state=\(stateID)"
    }
}

enum PermissionHelper {
    static func isAccessibilityTrusted(prompt: Bool) -> Bool {
        let options: CFDictionary = [
            kAXTrustedCheckOptionPrompt.takeUnretainedValue() as String: prompt
        ] as CFDictionary
        return AXIsProcessTrustedWithOptions(options)
    }

    static func openPrivacySettings() {
        if let url = URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility") {
            NSWorkspace.shared.open(url)
        }
    }
}
