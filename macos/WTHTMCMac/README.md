# WTHTMC macOS

这是 WTHTMC 的 macOS 原生版本源码。Windows 版使用 WinForms、Raw Input、DirectShow、Windows 注册表和 `user32.dll`，不能直接发布成 macOS 应用，所以这里使用 Swift + AppKit 单独实现。

## 功能

- 通过 macOS `CGEventTap` 监听全局键盘和鼠标输入。
- 输入触发后保存屏幕截图和摄像头照片。
- 连续输入按 5 秒间隔节流。
- 停止监测、退出程序、修改密码、关闭定时/登录启动需要密码。
- 支持菜单栏隐藏。
- 支持定时自动监测。
- 支持登录启动，使用 `~/Library/LaunchAgents/com.wthtmc.monitor.plist`。
- 监测中被强制结束后，下次启动会写入 `tamper.log`。

## macOS 限制

macOS 不提供 Windows Raw Input 那种稳定的“物理键盘/鼠标设备名”。因此 macOS 版不能做到和 Windows 版完全一样的设备级远程白名单；界面里的“远程校准”会记录当前事件来源信息并加入忽略列表。实际使用前请用“测试抓拍”和“远程校准”验证触发行为。

macOS 需要手动授权：

- 系统设置 -> 隐私与安全性 -> 辅助功能：允许 WTHTMC 监听键鼠。
- 系统设置 -> 隐私与安全性 -> 屏幕录制：允许 WTHTMC 截图。
- 系统设置 -> 隐私与安全性 -> 摄像头：允许 WTHTMC 拍照。

## 构建

需要在 Mac 上安装 Xcode 或 Command Line Tools。

```bash
cd macos/WTHTMCMac
swift build -c release
```

生成 `.app`：

```bash
cd macos/WTHTMCMac
chmod +x scripts/build_app.sh
./scripts/build_app.sh
open dist/WTHTMC.app
```

生成单文件 `.dmg` 版本：

```bash
cd macos/WTHTMCMac
chmod +x scripts/build_app.sh scripts/build_dmg.sh
./scripts/build_dmg.sh
```

产物位于：

```text
macos/WTHTMCMac/dist/WTHTMC-mac.dmg
```

说明：macOS 的 GUI 应用本体是 `.app` bundle，Finder 里看起来像一个应用，但底层是目录。对外分发时建议使用 `.dmg`，它是真正的单个文件。

生成可安装的 `.pkg` 安装包：

```bash
cd macos/WTHTMCMac
chmod +x scripts/build_app.sh scripts/build_pkg.sh
./scripts/build_pkg.sh
```

产物位于：

```text
macos/WTHTMCMac/dist/WTHTMC-mac.pkg
```

`.pkg` 双击后会通过 macOS 安装器把 `WTHTMC.app` 安装到 `/Applications`。

## 数据位置

配置文件：

```text
~/Library/Application Support/WTHTMC/config.json
```

运行状态：

```text
~/Library/Application Support/WTHTMC/runtime_state.json
```

默认证据目录：

```text
~/Pictures/WTHTMC
```
