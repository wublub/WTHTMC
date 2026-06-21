import AppKit

final class AppDelegate: NSObject, NSApplicationDelegate {
    private let configStore = ConfigStore()
    private var mainWindowController: MainWindowController?
    private var statusItem: NSStatusItem?

    func applicationDidFinishLaunching(_ notification: Notification) {
        var config = configStore.load()
        if !config.hasPassword {
            guard let password = PasswordDialogs.requestNewPassword(title: "设置 WTHTMC 密码") else {
                NSApp.terminate(nil)
                return
            }

            config.setPassword(password)
            configStore.save(config)
        }

        let launchedFromStartup = CommandLine.arguments.contains("--startup")
        let runtimeStore = RuntimeStateStore(path: configStore.runtimeStatePath)
        let controller = MainWindowController(
            configStore: configStore,
            runtimeStore: runtimeStore,
            config: config,
            launchedFromStartup: launchedFromStartup
        )
        mainWindowController = controller
        configureStatusMenu()

        if launchedFromStartup && config.hideToStatusWhenMonitoring {
            controller.hideToStatusItem()
        } else {
            controller.showWindow(nil)
            NSApp.activate(ignoringOtherApps: true)
        }
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool {
        false
    }

    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        guard let controller = mainWindowController else {
            return .terminateNow
        }

        return controller.canTerminateApplication() ? .terminateNow : .terminateCancel
    }

    func applicationWillTerminate(_ notification: Notification) {
        mainWindowController?.saveConfigFromUi()
    }

    private func configureStatusMenu() {
        let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
        item.button?.title = "WTHTMC"

        let menu = NSMenu()
        menu.addItem(NSMenuItem(title: "显示", action: #selector(showWindow), keyEquivalent: ""))
        menu.addItem(NSMenuItem(title: "隐藏", action: #selector(hideWindow), keyEquivalent: ""))
        menu.addItem(.separator())
        menu.addItem(NSMenuItem(title: "开始监测", action: #selector(startMonitoring), keyEquivalent: ""))
        menu.addItem(NSMenuItem(title: "停止监测", action: #selector(stopMonitoring), keyEquivalent: ""))
        menu.addItem(.separator())
        menu.addItem(NSMenuItem(title: "退出", action: #selector(quit), keyEquivalent: "q"))
        menu.items.forEach { $0.target = self }
        item.menu = menu
        statusItem = item
    }

    @objc private func showWindow() {
        mainWindowController?.showFromStatusItem()
    }

    @objc private func hideWindow() {
        mainWindowController?.hideToStatusItem()
    }

    @objc private func startMonitoring() {
        mainWindowController?.startMonitoring()
    }

    @objc private func stopMonitoring() {
        mainWindowController?.stopMonitoringWithPassword()
    }

    @objc private func quit() {
        guard let controller = mainWindowController else {
            NSApp.terminate(nil)
            return
        }

        controller.requestQuit()
    }
}
