import AppKit
import AVFoundation
import CoreGraphics
import Foundation
import ImageIO
import UniformTypeIdentifiers

final class CaptureService {
    var onStatusChanged: ((String, String?) -> Void)?
    var onCaptureCompleted: ((CaptureResult) -> Void)?

    private var config: AppConfig
    private var activeSessionDirectory: URL?
    private var triggerSourceKey: String?
    private var lastCaptureStartedAt = Date.distantPast
    private var captureCount = 0
    private var captureInProgress = false

    init(config: AppConfig) {
        self.config = config
    }

    var isCapturing: Bool {
        activeSessionDirectory != nil
    }

    func updateConfig(_ config: AppConfig) {
        self.config = config
    }

    func trigger(inputEvent: MonitoredInputEvent) {
        if activeSessionDirectory == nil {
            activeSessionDirectory = createSessionDirectory(prefix: "triggered")
            triggerSourceKey = config.normalizeSourceKey(inputEvent.deviceName)
            captureCount = 0
            lastCaptureStartedAt = Date.distantPast
        }

        let now = Date()
        let interval = TimeInterval(max(1, config.captureIntervalSeconds))
        let shouldCapture = now.timeIntervalSince(lastCaptureStartedAt) >= interval
        if shouldCapture {
            lastCaptureStartedAt = now
        }

        appendEventLog(inputEvent, action: shouldCapture ? "INPUT_CAPTURE" : "INPUT_THROTTLED")
        onStatusChanged?(
            shouldCapture ? "检测到输入，正在抓拍" : "检测到连续输入，已按 5 秒间隔节流",
            activeSessionDirectory?.path
        )

        if shouldCapture {
            Task { await captureOnce(reason: "input") }
        }
    }

    func stop() {
        activeSessionDirectory = nil
        triggerSourceKey = nil
        lastCaptureStartedAt = Date.distantPast
        onStatusChanged?("抓拍已停止", nil)
    }

    func captureOnce(reason: String) async {
        if captureInProgress {
            return
        }

        let previousSessionDirectory = activeSessionDirectory
        if reason == "test" {
            activeSessionDirectory = createSessionDirectory(prefix: "test")
        }

        guard let sessionDirectory = activeSessionDirectory else {
            return
        }

        captureInProgress = true
        defer {
            captureInProgress = false
            if reason == "test" {
                activeSessionDirectory = previousSessionDirectory
            }
        }

        let stamp = DateFormatter.fileStamp.string(from: Date())
        let screenPath = sessionDirectory.appendingPathComponent("\(stamp)_screen.jpg")
        let cameraPath = sessionDirectory.appendingPathComponent("\(stamp)_camera.jpg")

        var screenError: String?
        var cameraError: String?

        do {
            try captureScreen(to: screenPath)
        } catch {
            screenError = error.localizedDescription
        }

        do {
            try await CameraPhotoCapture.capture(to: cameraPath)
        } catch {
            cameraError = error.localizedDescription
        }

        captureCount += 1
        appendCaptureLog(
            directory: sessionDirectory,
            reason: reason,
            screenPath: screenPath,
            cameraPath: cameraPath,
            screenError: screenError,
            cameraError: cameraError
        )

        onCaptureCompleted?(CaptureResult(
            folder: sessionDirectory.path,
            screenPath: screenError == nil ? screenPath.path : nil,
            cameraPath: cameraError == nil && FileManager.default.fileExists(atPath: cameraPath.path) ? cameraPath.path : nil,
            screenError: screenError,
            cameraError: cameraError,
            captureCount: captureCount
        ))
    }

    private func createSessionDirectory(prefix: String) -> URL {
        let root = URL(fileURLWithPath: config.evidenceRoot, isDirectory: true)
        let directory = root.appendingPathComponent("\(DateFormatter.fileStamp.string(from: Date()))_\(prefix)", isDirectory: true)
        do {
            try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        } catch {
            NSLog("Failed to create evidence directory: \(error)")
        }
        return directory
    }

    private func appendEventLog(_ inputEvent: MonitoredInputEvent, action: String) {
        guard let directory = activeSessionDirectory else {
            return
        }

        let line = "\(DateFormatter.logStamp.string(from: inputEvent.timestamp))\t\(action)\t\(inputEvent.kind.label)\t\(inputEvent.dispositionLabel)\t\(inputEvent.deviceName)\n"
        append(line, to: directory.appendingPathComponent("event.log"))
    }

    private func appendCaptureLog(
        directory: URL,
        reason: String,
        screenPath: URL,
        cameraPath: URL,
        screenError: String?,
        cameraError: String?
    ) {
        let line = "\(DateFormatter.logStamp.string(from: Date()))\treason=\(reason)\tscreen=\(screenPath.lastPathComponent)\tcamera=\(cameraPath.lastPathComponent)\tscreen_error=\(screenError ?? "")\tcamera_error=\(cameraError ?? "")\n"
        append(line, to: directory.appendingPathComponent("capture.log"))
    }

    private func append(_ line: String, to url: URL) {
        guard let data = line.data(using: .utf8) else {
            return
        }

        if FileManager.default.fileExists(atPath: url.path),
           let handle = try? FileHandle(forWritingTo: url) {
            defer { try? handle.close() }
            try? handle.seekToEnd()
            try? handle.write(contentsOf: data)
            return
        }

        try? data.write(to: url, options: .atomic)
    }

    private func captureScreen(to url: URL) throws {
        guard let image = CGWindowListCreateImage(.null, .optionOnScreenOnly, kCGNullWindowID, [.bestResolution]) else {
            throw CaptureError.screenCaptureUnavailable
        }

        let scaled = try scaledImage(image)
        try saveJPEG(scaled, to: url, quality: config.screenJpegQuality)
    }

    private func scaledImage(_ image: CGImage) throws -> CGImage {
        let scale = CGFloat(max(20, min(100, config.screenScalePercent))) / 100.0
        let width = max(1, Int(CGFloat(image.width) * scale))
        let height = max(1, Int(CGFloat(image.height) * scale))
        let colorSpace = image.colorSpace ?? CGColorSpaceCreateDeviceRGB()

        guard let context = CGContext(
            data: nil,
            width: width,
            height: height,
            bitsPerComponent: 8,
            bytesPerRow: 0,
            space: colorSpace,
            bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue
        ) else {
            throw CaptureError.screenCaptureUnavailable
        }

        context.interpolationQuality = .low
        context.draw(image, in: CGRect(x: 0, y: 0, width: width, height: height))
        guard let output = context.makeImage() else {
            throw CaptureError.screenCaptureUnavailable
        }
        return output
    }

    private func saveJPEG(_ image: CGImage, to url: URL, quality: Double) throws {
        guard let destination = CGImageDestinationCreateWithURL(
            url as CFURL,
            UTType.jpeg.identifier as CFString,
            1,
            nil
        ) else {
            throw CaptureError.imageWriteFailed
        }

        let options: [CFString: Any] = [
            kCGImageDestinationLossyCompressionQuality: max(0.2, min(0.85, quality))
        ]
        CGImageDestinationAddImage(destination, image, options as CFDictionary)
        if !CGImageDestinationFinalize(destination) {
            throw CaptureError.imageWriteFailed
        }
    }
}

struct CaptureResult {
    let folder: String
    let screenPath: String?
    let cameraPath: String?
    let screenError: String?
    let cameraError: String?
    let captureCount: Int
}

enum CaptureError: LocalizedError {
    case screenCaptureUnavailable
    case imageWriteFailed
    case cameraUnavailable
    case cameraPermissionDenied
    case cameraCaptureFailed

    var errorDescription: String? {
        switch self {
        case .screenCaptureUnavailable:
            return "屏幕截图失败。请在系统设置里允许屏幕录制权限。"
        case .imageWriteFailed:
            return "保存图片失败。"
        case .cameraUnavailable:
            return "未找到摄像头。"
        case .cameraPermissionDenied:
            return "摄像头权限被拒绝。"
        case .cameraCaptureFailed:
            return "摄像头抓拍失败。"
        }
    }
}

private final class CameraPhotoCapture: NSObject, AVCapturePhotoCaptureDelegate {
    private let session = AVCaptureSession()
    private let output = AVCapturePhotoOutput()
    private var continuation: CheckedContinuation<Data, Error>?

    static func capture(to url: URL) async throws {
        let granted = await AVCaptureDevice.requestAccess(for: .video)
        guard granted else {
            throw CaptureError.cameraPermissionDenied
        }

        let capturer = CameraPhotoCapture()
        let data = try await capturer.capture()
        try data.write(to: url, options: .atomic)
    }

    private func capture() async throws -> Data {
        guard let device = AVCaptureDevice.default(for: .video) else {
            throw CaptureError.cameraUnavailable
        }

        let input = try AVCaptureDeviceInput(device: device)
        session.beginConfiguration()
        session.sessionPreset = .photo
        guard session.canAddInput(input), session.canAddOutput(output) else {
            session.commitConfiguration()
            throw CaptureError.cameraCaptureFailed
        }
        session.addInput(input)
        session.addOutput(output)
        session.commitConfiguration()

        session.startRunning()
        defer { session.stopRunning() }

        return try await withCheckedThrowingContinuation { continuation in
            self.continuation = continuation
            output.capturePhoto(with: AVCapturePhotoSettings(), delegate: self)
        }
    }

    func photoOutput(
        _ output: AVCapturePhotoOutput,
        didFinishProcessingPhoto photo: AVCapturePhoto,
        error: Error?
    ) {
        if let error {
            continuation?.resume(throwing: error)
            continuation = nil
            return
        }

        guard let data = photo.fileDataRepresentation() else {
            continuation?.resume(throwing: CaptureError.cameraCaptureFailed)
            continuation = nil
            return
        }

        continuation?.resume(returning: data)
        continuation = nil
    }
}
