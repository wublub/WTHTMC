import AppKit

enum PasswordDialogs {
    static func confirm(config: AppConfig, message: String) -> Bool {
        let alert = NSAlert()
        alert.messageText = message
        alert.informativeText = "请输入 WTHTMC 密码。"
        alert.alertStyle = .warning
        alert.addButton(withTitle: "确认")
        alert.addButton(withTitle: "取消")

        let field = NSSecureTextField(frame: NSRect(x: 0, y: 0, width: 280, height: 24))
        field.placeholderString = "密码"
        alert.accessoryView = field

        while true {
            let response = alert.runModal()
            guard response == .alertFirstButtonReturn else {
                return false
            }

            if config.verifyPassword(field.stringValue) {
                return true
            }

            NSSound.beep()
            alert.informativeText = "密码不正确，请重新输入。"
            field.stringValue = ""
        }
    }

    static func requestNewPassword(title: String) -> String? {
        let alert = NSAlert()
        alert.messageText = title
        alert.informativeText = "停止监测、退出程序、修改密码都需要这个密码。"
        alert.alertStyle = .informational
        alert.addButton(withTitle: "保存")
        alert.addButton(withTitle: "取消")

        let stack = NSStackView()
        stack.orientation = .vertical
        stack.spacing = 8
        stack.translatesAutoresizingMaskIntoConstraints = false

        let password = NSSecureTextField()
        password.placeholderString = "密码，至少 4 位"
        let confirmation = NSSecureTextField()
        confirmation.placeholderString = "确认密码"

        stack.addArrangedSubview(password)
        stack.addArrangedSubview(confirmation)
        stack.widthAnchor.constraint(equalToConstant: 300).isActive = true
        alert.accessoryView = stack

        while true {
            let response = alert.runModal()
            guard response == .alertFirstButtonReturn else {
                return nil
            }

            if password.stringValue.count < 4 {
                NSSound.beep()
                alert.informativeText = "密码至少 4 位。"
                continue
            }

            if password.stringValue != confirmation.stringValue {
                NSSound.beep()
                alert.informativeText = "两次输入不一致。"
                confirmation.stringValue = ""
                continue
            }

            return password.stringValue
        }
    }
}
