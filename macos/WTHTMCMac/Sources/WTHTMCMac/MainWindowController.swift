import AppKit

final class MainWindowController: NSWindowController, NSWindowDelegate {
    private let configStore: ConfigStore
    private let runtimeStore: RuntimeStateStore
    private var config: AppConfig
    private let inputMonitor = InputMonitor()
    private let captureService: CaptureService

    private var monitoring = false
    private var allowQuit = false
    private var automationTimer: Timer?
    private var recentEvents: [MonitoredInputEvent] = []
    private var remoteCalibrationSources: Set<String>?
    private var calibrationStartedMonitor = false
    private var lastScheduleStartAttempt = Date.distantPast

    private let stateLabel = NSTextField(labelWithString: "未监测")
    private let detailLabel = NSTextField(wrappingLabelWithString: "请先做一次远程校准。")
    private let captureCountLabel = NSTextField(labelWithString: "0")
    private let folderLabel = NSTextField(wrappingLabelWithString: "")
    private let recentTable = NSTableView()
    private let evidenceField = NSTextField()
    private let hideCheckbox = NSButton(checkboxWithTitle: "开始监测后隐藏到菜单栏", target: nil, action: nil)
    private let startupCheckbox = NSButton(checkboxWithTitle: "登录时启动并隐藏", target: nil, action: nil)
    private let scheduleCheckbox = NSButton(checkboxWithTitle: "自动监测", target: nil, action: nil)
    private let scheduleStartField = NSTextField()
    private let scheduleEndField = NSTextField()
    private let startButton = NSButton(title: "开始监测", target: nil, action: nil)
    private let stopButton = NSButton(title: "停止监测", target: nil, action: nil)
    private let hideButton = NSButton(title: "隐藏", target: nil, action: nil)
    private let tableDataSource = RecentEventDataSource()

    init(
        configStore: ConfigStore,
        runtimeStore: RuntimeStateStore,
        config: AppConfig,
        launchedFromStartup: Bool
    ) {
        self.configStore = configStore
        self.runtimeStore = runtimeStore
        self.config = config
        self.captureService = CaptureService(config: config)

        let window = NSWindow(
            contentRect: NSRect(x: 0, y: 0, width: 980, height: 720),
            styleMask: [.titled, .closable, .miniaturizable, .resizable],
            backing: .buffered,
            defer: false
        )
        window.title = "WTHTMC macOS 本机输入监测"
        window.minSize = NSSize(width: 900, height: 640)
        super.init(window: window)
        window.delegate = self
        buildLayout()
        wireEvents()
        loadConfigToUi()
        updateState(active: false, title: "未监测", detail: "macOS 版会监听全局键鼠输入，触发后保存屏幕截图和摄像头照片。")
        checkUnexpectedExit()
        applyScheduleAutomation()

        if launchedFromStartup {
            window.orderOut(nil)
        }
    }

    required init?(coder: NSCoder) {
        fatalError("init(coder:) has not been implemented")
    }

    func windowShouldClose(_ sender: NSWindow) -> Bool {
        if allowQuit {
            return true
        }

        requestQuit()
        return false
    }

    func showFromStatusItem() {
        showWindow(nil)
        window?.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)
    }

    func hideToStatusItem() {
        window?.orderOut(nil)
    }

    func requestQuit() {
        if canTerminateApplication() {
            NSApp.terminate(nil)
        }
    }

    func canTerminateApplication() -> Bool {
        if allowQuit {
            return true
        }

        guard PasswordDialogs.confirm(config: config, message: "退出程序需要密码") else {
            return false
        }

        if monitoring || captureService.isCapturing {
            runtimeStore.markMonitoringStopped(reason: "exit")
        }
        allowQuit = true
        return true
    }

    @discardableResult
    func startMonitoring(reason: String = "manual") -> Bool {
        if monitoring {
            return true
        }

        saveConfigFromUi()
        captureService.updateConfig(config)

        do {
            try FileManager.default.createDirectory(atPath: config.evidenceRoot, withIntermediateDirectories: true)
            try inputMonitor.start()
        } catch {
            updateState(active: false, title: "未监测", detail: error.localizedDescription)
            return false
        }

        monitoring = true
        startButton.isEnabled = false
        stopButton.isEnabled = true
        runtimeStore.markMonitoringStarted(reason: reason)
        updateState(active: true, title: "监测中", detail: "检测到未忽略输入会立即抓拍，连续操作最多每 5 秒保存一次。")
        if config.hideToStatusWhenMonitoring {
            hideToStatusItem()
        }
        return true
    }

    func stopMonitoringWithPassword() {
        guard monitoring || captureService.isCapturing else {
            return
        }

        guard PasswordDialogs.confirm(config: config, message: "停止监测需要密码") else {
            return
        }

        stopMonitoring(reason: "manual", detail: "监测已停止。")
    }

    func saveConfigFromUi() {
        config.evidenceRoot = evidenceField.stringValue.trimmingCharacters(in: .whitespacesAndNewlines)
        if config.evidenceRoot.isEmpty {
            config.evidenceRoot = AppConfig.createDefault().evidenceRoot
        }
        config.hideToStatusWhenMonitoring = hideCheckbox.state == .on
        config.startWithMacOS = startupCheckbox.state == .on
        config.useMonitoringSchedule = scheduleCheckbox.state == .on
        config.scheduleStartTime = normalizedTime(scheduleStartField.stringValue, fallback: "22:00")
        config.scheduleEndTime = normalizedTime(scheduleEndField.stringValue, fallback: "07:00")
        configStore.save(config)
        captureService.updateConfig(config)
    }

    private func buildLayout() {
        guard let content = window?.contentView else {
            return
        }
        content.wantsLayer = true
        content.layer?.backgroundColor = NSColor.windowBackgroundColor.cgColor

        let root = NSStackView()
        root.orientation = .vertical
        root.spacing = 16
        root.edgeInsets = NSEdgeInsets(top: 22, left: 24, bottom: 22, right: 24)
        root.translatesAutoresizingMaskIntoConstraints = false
        content.addSubview(root)
        NSLayoutConstraint.activate([
            root.leadingAnchor.constraint(equalTo: content.leadingAnchor),
            root.trailingAnchor.constraint(equalTo: content.trailingAnchor),
            root.topAnchor.constraint(equalTo: content.topAnchor),
            root.bottomAnchor.constraint(equalTo: content.bottomAnchor)
        ])

        let header = NSStackView()
        header.orientation = .horizontal
        header.alignment = .centerY
        header.spacing = 10
        let title = NSTextField(labelWithString: "WTHTMC")
        title.font = .systemFont(ofSize: 26, weight: .bold)
        let subtitle = NSTextField(labelWithString: "macOS 本机输入监测取证")
        subtitle.textColor = .secondaryLabelColor
        let titleStack = NSStackView(views: [title, subtitle])
        titleStack.orientation = .vertical
        titleStack.spacing = 2

        hideButton.target = self
        hideButton.action = #selector(hideAction)
        startButton.target = self
        startButton.action = #selector(startAction)
        stopButton.target = self
        stopButton.action = #selector(stopAction)
        stopButton.isEnabled = false
        header.addArrangedSubview(titleStack)
        header.addArrangedSubview(NSView())
        header.addArrangedSubview(hideButton)
        header.addArrangedSubview(startButton)
        header.addArrangedSubview(stopButton)
        root.addArrangedSubview(header)

        root.addArrangedSubview(statusSection())
        root.addArrangedSubview(settingsSection())
        root.addArrangedSubview(inputSection())
    }

    private func statusSection() -> NSView {
        let section = card()
        let stack = verticalStack()
        section.addSubview(stack)
        pin(stack, to: section, inset: 16)

        let heading = label("监测状态", size: 15, weight: .semibold)
        stateLabel.font = .systemFont(ofSize: 28, weight: .bold)
        captureCountLabel.font = .monospacedDigitSystemFont(ofSize: 28, weight: .bold)
        detailLabel.textColor = .secondaryLabelColor
        folderLabel.textColor = .secondaryLabelColor

        let metrics = NSStackView()
        metrics.orientation = .horizontal
        metrics.alignment = .top
        metrics.distribution = .fillEqually
        metrics.spacing = 18
        metrics.addArrangedSubview(metric(title: "当前状态", value: stateLabel))
        metrics.addArrangedSubview(metric(title: "抓拍次数", value: captureCountLabel))

        stack.addArrangedSubview(heading)
        stack.addArrangedSubview(metrics)
        stack.addArrangedSubview(detailLabel)
        stack.addArrangedSubview(folderLabel)
        return section
    }

    private func settingsSection() -> NSView {
        let section = card()
        let stack = verticalStack()
        section.addSubview(stack)
        pin(stack, to: section, inset: 16)

        stack.addArrangedSubview(label("抓拍与自动化", size: 15, weight: .semibold))

        let folderRow = NSStackView()
        folderRow.orientation = .horizontal
        folderRow.spacing = 8
        evidenceField.placeholderString = "证据保存目录"
        let chooseButton = NSButton(title: "选择", target: self, action: #selector(chooseFolderAction))
        let openButton = NSButton(title: "打开目录", target: self, action: #selector(openFolderAction))
        let testButton = NSButton(title: "测试抓拍", target: self, action: #selector(testCaptureAction))
        folderRow.addArrangedSubview(evidenceField)
        folderRow.addArrangedSubview(chooseButton)
        folderRow.addArrangedSubview(openButton)
        folderRow.addArrangedSubview(testButton)
        stack.addArrangedSubview(folderRow)

        let scheduleRow = NSStackView()
        scheduleRow.orientation = .horizontal
        scheduleRow.alignment = .centerY
        scheduleRow.spacing = 10
        scheduleCheckbox.target = self
        scheduleCheckbox.action = #selector(scheduleChanged)
        scheduleStartField.placeholderString = "22:00"
        scheduleEndField.placeholderString = "07:00"
        scheduleStartField.widthAnchor.constraint(equalToConstant: 70).isActive = true
        scheduleEndField.widthAnchor.constraint(equalToConstant: 70).isActive = true
        scheduleRow.addArrangedSubview(scheduleCheckbox)
        scheduleRow.addArrangedSubview(NSTextField(labelWithString: "开始"))
        scheduleRow.addArrangedSubview(scheduleStartField)
        scheduleRow.addArrangedSubview(NSTextField(labelWithString: "结束"))
        scheduleRow.addArrangedSubview(scheduleEndField)
        scheduleRow.addArrangedSubview(NSView())
        stack.addArrangedSubview(scheduleRow)

        let optionRow = NSStackView()
        optionRow.orientation = .horizontal
        optionRow.spacing = 18
        hideCheckbox.target = self
        hideCheckbox.action = #selector(configChanged)
        startupCheckbox.target = self
        startupCheckbox.action = #selector(startupChanged)
        let passwordButton = NSButton(title: "修改密码", target: self, action: #selector(changePasswordAction))
        let permissionButton = NSButton(title: "打开权限设置", target: self, action: #selector(openPermissionsAction))
        optionRow.addArrangedSubview(hideCheckbox)
        optionRow.addArrangedSubview(startupCheckbox)
        optionRow.addArrangedSubview(passwordButton)
        optionRow.addArrangedSubview(permissionButton)
        optionRow.addArrangedSubview(NSView())
        stack.addArrangedSubview(optionRow)

        let note = NSTextField(wrappingLabelWithString: "macOS 需要辅助功能、屏幕录制和摄像头权限。第一次测试抓拍或开始监测时系统会提示授权。")
        note.textColor = .secondaryLabelColor
        stack.addArrangedSubview(note)
        return section
    }

    private func inputSection() -> NSView {
        let section = card()
        let stack = verticalStack()
        section.addSubview(stack)
        pin(stack, to: section, inset: 16)

        let headingRow = NSStackView()
        headingRow.orientation = .horizontal
        headingRow.spacing = 8
        headingRow.addArrangedSubview(label("输入来源", size: 15, weight: .semibold))
        headingRow.addArrangedSubview(NSView())
        headingRow.addArrangedSubview(NSButton(title: "远程校准", target: self, action: #selector(remoteCalibrationAction)))
        headingRow.addArrangedSubview(NSButton(title: "忽略选中", target: self, action: #selector(ignoreSelectedAction)))
        headingRow.addArrangedSubview(NSButton(title: "设为触发", target: self, action: #selector(unignoreSelectedAction)))
        headingRow.addArrangedSubview(NSButton(title: "清空列表", target: self, action: #selector(clearListAction)))
        stack.addArrangedSubview(headingRow)

        recentTable.addTableColumn(tableColumn(identifier: "time", title: "时间", width: 90))
        recentTable.addTableColumn(tableColumn(identifier: "kind", title: "类型", width: 70))
        recentTable.addTableColumn(tableColumn(identifier: "state", title: "状态", width: 90))
        recentTable.addTableColumn(tableColumn(identifier: "source", title: "来源", width: 560))
        recentTable.dataSource = tableDataSource
        recentTable.delegate = tableDataSource
        recentTable.usesAlternatingRowBackgroundColors = true

        let scroll = NSScrollView()
        scroll.documentView = recentTable
        scroll.hasVerticalScroller = true
        scroll.heightAnchor.constraint(greaterThanOrEqualToConstant: 210).isActive = true
        stack.addArrangedSubview(scroll)

        let note = NSTextField(wrappingLabelWithString: "说明：macOS 不暴露 Windows Raw Input 那种物理设备名，这里显示的是可用的事件来源信息。")
        note.textColor = .secondaryLabelColor
        stack.addArrangedSubview(note)
        return section
    }

    private func wireEvents() {
        inputMonitor.onInput = { [weak self] event in
            self?.handleInput(event)
        }
        captureService.onStatusChanged = { [weak self] status, folder in
            self?.detailLabel.stringValue = status
            if let folder {
                self?.folderLabel.stringValue = folder
            }
        }
        captureService.onCaptureCompleted = { [weak self] result in
            self?.captureCountLabel.stringValue = "\(result.captureCount)"
            let camera = result.cameraPath.map { URL(fileURLWithPath: $0).lastPathComponent }
                ?? "摄像头：\(result.cameraError ?? "未保存")"
            let screen = result.screenPath.map { URL(fileURLWithPath: $0).lastPathComponent }
                ?? "截图：\(result.screenError ?? "未保存")"
            self?.detailLabel.stringValue = "最近保存：\(screen)  \(camera)"
            self?.folderLabel.stringValue = result.folder
        }

        automationTimer = Timer.scheduledTimer(withTimeInterval: 30, repeats: true) { [weak self] _ in
            self?.runAutomationTick()
        }
    }

    private func loadConfigToUi() {
        evidenceField.stringValue = config.evidenceRoot
        hideCheckbox.state = config.hideToStatusWhenMonitoring ? .on : .off
        startupCheckbox.state = (config.startWithMacOS || LaunchAgentManager.isEnabled()) ? .on : .off
        scheduleCheckbox.state = config.useMonitoringSchedule ? .on : .off
        scheduleStartField.stringValue = config.scheduleStartTime
        scheduleEndField.stringValue = config.scheduleEndTime
        folderLabel.stringValue = config.evidenceRoot
    }

    private func handleInput(_ raw: MonitoredInputEvent) {
        let ignored = config.shouldIgnoreInput(sourceName: raw.deviceName)
        let event = MonitoredInputEvent(
            timestamp: raw.timestamp,
            kind: raw.kind,
            deviceName: raw.deviceName,
            isIgnored: ignored
        )

        if var calibration = remoteCalibrationSources {
            calibration.insert(config.normalizeSourceKey(event.deviceName))
            remoteCalibrationSources = calibration
            recentEvents.insert(event, at: 0)
            if recentEvents.count > 60 {
                recentEvents.removeLast(recentEvents.count - 60)
            }
            tableDataSource.events = recentEvents
            recentTable.reloadData()
            return
        }

        recentEvents.insert(event, at: 0)
        if recentEvents.count > 60 {
            recentEvents.removeLast(recentEvents.count - 60)
        }
        tableDataSource.events = recentEvents
        recentTable.reloadData()

        guard monitoring else {
            return
        }

        if event.isIgnored {
            detailLabel.stringValue = "已忽略：\(event.deviceName)"
            return
        }

        captureService.trigger(inputEvent: event)
        updateState(active: true, title: "已触发", detail: "检测到输入，已保存证据。")
    }

    private func stopMonitoring(reason: String, detail: String) {
        monitoring = false
        inputMonitor.stop()
        captureService.stop()
        startButton.isEnabled = true
        stopButton.isEnabled = false
        runtimeStore.markMonitoringStopped(reason: reason)
        updateState(active: false, title: "未监测", detail: detail)
    }

    private func updateState(active: Bool, title: String, detail: String) {
        stateLabel.stringValue = title
        stateLabel.textColor = title == "已触发" ? .systemRed : (active ? .systemGreen : .systemOrange)
        detailLabel.stringValue = detail
    }

    private func checkUnexpectedExit() {
        let state = runtimeStore.load()
        guard state.monitoringActive else {
            return
        }

        let line = "\(DateFormatter.logStamp.string(from: Date()))\t检测到上次监测可能被强制结束。LastStartedAt=\(state.lastStartedAt?.description ?? "") LastHeartbeatAt=\(state.lastHeartbeatAt?.description ?? "")\n"
        let url = URL(fileURLWithPath: config.evidenceRoot, isDirectory: true).appendingPathComponent("tamper.log")
        try? FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        if let data = line.data(using: .utf8) {
            if FileManager.default.fileExists(atPath: url.path),
               let handle = try? FileHandle(forWritingTo: url) {
                defer { try? handle.close() }
                try? handle.seekToEnd()
                try? handle.write(contentsOf: data)
            } else {
                try? data.write(to: url, options: .atomic)
            }
        }
        runtimeStore.markUnexpectedExitHandled()
        detailLabel.stringValue = "检测到上次监测可能被强制结束，已记录到 tamper.log。"
    }

    private func runAutomationTick() {
        if monitoring {
            runtimeStore.markHeartbeat()
        }
        applyScheduleAutomation()
    }

    private func applyScheduleAutomation() {
        guard config.useMonitoringSchedule else {
            return
        }

        let now = Date()
        if isWithinSchedule(now) {
            if monitoring || now.timeIntervalSince(lastScheduleStartAttempt) < 60 {
                return
            }
            lastScheduleStartAttempt = now
            _ = startMonitoring(reason: "schedule")
        } else if monitoring {
            stopMonitoring(reason: "schedule", detail: "已离开定时自动监测时间范围，监测已自动关闭。")
        }
    }

    private func isWithinSchedule(_ date: Date) -> Bool {
        let now = minutesSinceMidnight(date)
        let start = parseMinutes(config.scheduleStartTime, fallback: 22 * 60)
        let end = parseMinutes(config.scheduleEndTime, fallback: 7 * 60)
        if start == end {
            return true
        }
        if start < end {
            return now >= start && now < end
        }
        return now >= start || now < end
    }

    private func minutesSinceMidnight(_ date: Date) -> Int {
        let components = Calendar.current.dateComponents([.hour, .minute], from: date)
        return (components.hour ?? 0) * 60 + (components.minute ?? 0)
    }

    private func parseMinutes(_ value: String, fallback: Int) -> Int {
        let pieces = value.split(separator: ":")
        guard pieces.count == 2,
              let hour = Int(pieces[0]),
              let minute = Int(pieces[1]),
              (0..<24).contains(hour),
              (0..<60).contains(minute) else {
            return fallback
        }
        return hour * 60 + minute
    }

    private func normalizedTime(_ value: String, fallback: String) -> String {
        let minutes = parseMinutes(value, fallback: parseMinutes(fallback, fallback: 0))
        return String(format: "%02d:%02d", minutes / 60, minutes % 60)
    }

    @objc private func startAction() {
        _ = startMonitoring()
    }

    @objc private func stopAction() {
        stopMonitoringWithPassword()
    }

    @objc private func hideAction() {
        hideToStatusItem()
    }

    @objc private func chooseFolderAction() {
        let panel = NSOpenPanel()
        panel.canChooseDirectories = true
        panel.canChooseFiles = false
        panel.allowsMultipleSelection = false
        panel.directoryURL = URL(fileURLWithPath: config.evidenceRoot, isDirectory: true)
        if panel.runModal() == .OK, let url = panel.url {
            evidenceField.stringValue = url.path
            saveConfigFromUi()
            folderLabel.stringValue = url.path
        }
    }

    @objc private func openFolderAction() {
        saveConfigFromUi()
        let url = URL(fileURLWithPath: config.evidenceRoot, isDirectory: true)
        try? FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
        NSWorkspace.shared.open(url)
    }

    @objc private func testCaptureAction() {
        saveConfigFromUi()
        Task { await captureService.captureOnce(reason: "test") }
    }

    @objc private func configChanged() {
        saveConfigFromUi()
    }

    @objc private func scheduleChanged() {
        if scheduleCheckbox.state == .off,
           !PasswordDialogs.confirm(config: config, message: "关闭定时自动监测需要密码") {
            scheduleCheckbox.state = .on
            return
        }
        saveConfigFromUi()
        applyScheduleAutomation()
    }

    @objc private func startupChanged() {
        let enable = startupCheckbox.state == .on
        if !enable,
           !PasswordDialogs.confirm(config: config, message: "关闭登录启动需要密码") {
            startupCheckbox.state = .on
            return
        }

        saveConfigFromUi()
        do {
            let executablePath = Bundle.main.executablePath ?? CommandLine.arguments[0]
            try LaunchAgentManager.setEnabled(enable, executablePath: executablePath)
            detailLabel.stringValue = enable ? "已开启登录启动。" : "已关闭登录启动。"
        } catch {
            startupCheckbox.state = enable ? .off : .on
            config.startWithMacOS = startupCheckbox.state == .on
            configStore.save(config)
            detailLabel.stringValue = "登录启动设置失败：\(error.localizedDescription)"
        }
    }

    @objc private func changePasswordAction() {
        guard PasswordDialogs.confirm(config: config, message: "修改密码前请先输入旧密码") else {
            return
        }
        guard let password = PasswordDialogs.requestNewPassword(title: "修改 WTHTMC 密码") else {
            return
        }
        config.setPassword(password)
        configStore.save(config)
    }

    @objc private func openPermissionsAction() {
        PermissionHelper.openPrivacySettings()
    }

    @objc private func remoteCalibrationAction() {
        guard PasswordDialogs.confirm(config: config, message: "远程校准会忽略接下来 15 秒捕获到的输入来源") else {
            return
        }

        if !inputMonitor.isRunning {
            do {
                try inputMonitor.start()
                calibrationStartedMonitor = true
            } catch {
                detailLabel.stringValue = error.localizedDescription
                return
            }
        }

        remoteCalibrationSources = []
        detailLabel.stringValue = "远程校准中：请只通过远程控制操作鼠标和键盘 15 秒。"
        DispatchQueue.main.asyncAfter(deadline: .now() + 15) { [weak self] in
            self?.finishRemoteCalibration()
        }
    }

    private func finishRemoteCalibration() {
        guard let sources = remoteCalibrationSources else {
            return
        }

        for source in sources {
            config.ignoredSourceKeys.insert(source)
        }
        remoteCalibrationSources = nil
        if calibrationStartedMonitor && !monitoring {
            inputMonitor.stop()
        }
        calibrationStartedMonitor = false
        saveConfigFromUi()
        detailLabel.stringValue = sources.isEmpty
            ? "远程校准完成：没有捕获到输入来源。"
            : "远程校准完成：已忽略 \(sources.count) 个输入来源。"
    }

    @objc private func ignoreSelectedAction() {
        guard let event = selectedEvent() else {
            detailLabel.stringValue = "请先选中一行输入来源。"
            return
        }

        config.ignoredSourceKeys.insert(config.normalizeSourceKey(event.deviceName))
        saveConfigFromUi()
        detailLabel.stringValue = "已忽略：\(event.deviceName)"
        reloadEventDisposition()
    }

    @objc private func unignoreSelectedAction() {
        guard let event = selectedEvent() else {
            detailLabel.stringValue = "请先选中一行输入来源。"
            return
        }

        config.ignoredSourceKeys.remove(config.normalizeSourceKey(event.deviceName))
        saveConfigFromUi()
        detailLabel.stringValue = "已设为触发：\(event.deviceName)"
        reloadEventDisposition()
    }

    @objc private func clearListAction() {
        recentEvents.removeAll()
        tableDataSource.events = recentEvents
        recentTable.reloadData()
    }

    private func selectedEvent() -> MonitoredInputEvent? {
        let row = recentTable.selectedRow
        guard row >= 0 && row < recentEvents.count else {
            return nil
        }
        return recentEvents[row]
    }

    private func reloadEventDisposition() {
        recentEvents = recentEvents.map { event in
            MonitoredInputEvent(
                timestamp: event.timestamp,
                kind: event.kind,
                deviceName: event.deviceName,
                isIgnored: config.shouldIgnoreInput(sourceName: event.deviceName)
            )
        }
        tableDataSource.events = recentEvents
        recentTable.reloadData()
    }

    private func card() -> NSView {
        let view = NSBox()
        view.boxType = .custom
        view.borderType = .lineBorder
        view.cornerRadius = 8
        view.contentViewMargins = NSSize(width: 0, height: 0)
        view.translatesAutoresizingMaskIntoConstraints = false
        return view
    }

    private func verticalStack() -> NSStackView {
        let stack = NSStackView()
        stack.orientation = .vertical
        stack.spacing = 12
        stack.translatesAutoresizingMaskIntoConstraints = false
        return stack
    }

    private func label(_ text: String, size: CGFloat, weight: NSFont.Weight) -> NSTextField {
        let field = NSTextField(labelWithString: text)
        field.font = .systemFont(ofSize: size, weight: weight)
        return field
    }

    private func metric(title: String, value: NSTextField) -> NSView {
        let stack = NSStackView()
        stack.orientation = .vertical
        stack.spacing = 4
        let label = NSTextField(labelWithString: title)
        label.textColor = .secondaryLabelColor
        stack.addArrangedSubview(label)
        stack.addArrangedSubview(value)
        return stack
    }

    private func pin(_ child: NSView, to parent: NSView, inset: CGFloat) {
        NSLayoutConstraint.activate([
            child.leadingAnchor.constraint(equalTo: parent.leadingAnchor, constant: inset),
            child.trailingAnchor.constraint(equalTo: parent.trailingAnchor, constant: -inset),
            child.topAnchor.constraint(equalTo: parent.topAnchor, constant: inset),
            child.bottomAnchor.constraint(equalTo: parent.bottomAnchor, constant: -inset)
        ])
    }

    private func tableColumn(identifier: String, title: String, width: CGFloat) -> NSTableColumn {
        let column = NSTableColumn(identifier: NSUserInterfaceItemIdentifier(identifier))
        column.title = title
        column.width = width
        return column
    }
}

private final class RecentEventDataSource: NSObject, NSTableViewDataSource, NSTableViewDelegate {
    var events: [MonitoredInputEvent] = []

    func numberOfRows(in tableView: NSTableView) -> Int {
        events.count
    }

    func tableView(
        _ tableView: NSTableView,
        viewFor tableColumn: NSTableColumn?,
        row: Int
    ) -> NSView? {
        guard row < events.count else {
            return nil
        }

        let event = events[row]
        let identifier = tableColumn?.identifier.rawValue ?? ""
        let text: String
        switch identifier {
        case "time":
            text = DateFormatter.eventTime.string(from: event.timestamp)
        case "kind":
            text = event.kind.label
        case "state":
            text = event.dispositionLabel
        case "source":
            text = event.deviceName
        default:
            text = ""
        }

        let cell = NSTextField(labelWithString: text)
        cell.lineBreakMode = .byTruncatingMiddle
        return cell
    }
}
