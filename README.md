# WTHTMC

WTHTMC 是一个 Windows 本机键盘/鼠标监测取证工具。它适合在你离开自己的电脑、但仍需要通过 UU 远程等工具操作电脑时使用：程序会尽量识别并忽略你的远程输入，一旦检测到电脑旁边的本机键盘或鼠标操作，就保存屏幕截图和摄像头照片。

> 仅用于你拥有或被授权管理的电脑。不要用于未授权监控他人。

## 功能

- 通过 Windows Raw Input 识别键盘、鼠标输入来源。
- 支持 UU/GameViewer 远程输入校准，远程操作可加入忽略列表。
- 本机键盘/鼠标输入触发后立即保存屏幕截图和摄像头照片。
- 连续输入时按 5 秒节流，避免短时间内大量重复抓拍。
- 屏幕截图保存为低清晰度 JPG，减少文件体积。
- 摄像头抓拍使用 FFmpeg DirectShow。
- 停止监测、退出程序、修改密码、忽略设备、远程校准都需要密码。
- 支持后台隐藏到托盘。
- 支持开机启动；开机启动时自动隐藏到托盘。
- 支持全局快捷键：
  - `Ctrl+Alt+M`：开始/停止监测
  - `Ctrl+Alt+H`：呼出/隐藏窗口

## 使用方式

1. 运行 `WTHTMC.exe`。
2. 第一次启动时设置密码。请记住这个密码，停止监测和退出都需要它。
3. 如果你通过 UU 远程操作电脑，先点击 `远程校准`。
4. 校准期间只使用 UU 远程完成提示中的鼠标移动、点击、滚轮、键盘输入和拖拽，不要让电脑旁边的人碰键鼠。
5. 点击 `刷新` 选择摄像头，必要时点击 `测试抓拍` 确认截图和摄像头照片能保存。
6. 点击 `开始监测`。
7. 如果勾选了 `开始监测后自动后台隐藏`，窗口会隐藏到托盘。之后可用 `Ctrl+Alt+H` 呼出。
8. 需要开机启动时，勾选 `开机启动并隐藏到托盘`。关闭开机启动需要密码。

开始监测后：

- 你的 UU 远程输入会被忽略。
- 其他未忽略的键盘/鼠标输入会立即触发抓拍。
- 如果对方连续操作，5 秒内只记录事件，不重复抓拍；超过 5 秒后再次操作会再次抓拍。

## 数据保存位置

配置文件保存到：

```text
%APPDATA%\WTHTMC\config.json
```

配置文件包含证据保存目录、设备过滤规则、摄像头名称、截图质量、后台隐藏设置和密码哈希。程序不保存明文密码。

截图、摄像头照片和日志保存到界面里设置的“证据保存目录”。新配置默认使用：

```text
%USERPROFILE%\Pictures\WTHTMC
```

触发后的目录格式类似：

```text
20260620_130000_triggered\
```

里面通常包含：

```text
*_screen.jpg
*_camera.jpg
event.log
capture.log
```

远程校准报告保存在：

```text
calibration\remote_*.txt
```

## 构建

需要安装 .NET SDK 8 或更新版本。

还原依赖：

```powershell
dotnet restore WTHTMC\WTHTMC.csproj -r win-x64 -p:NuGetAudit=false
```

构建检查：

```powershell
dotnet build WTHTMC\WTHTMC.csproj -c Release
```

发布单文件 exe：

```powershell
dotnet publish WTHTMC\WTHTMC.csproj `
  -c Release `
  -r win-x64 `
  --self-contained true `
  --no-restore `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:IncludeAllContentForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true `
  -p:DebugType=None `
  -p:DebugSymbols=false `
  -o dist\WTHTMC-onefile
```

发布完成后，单文件版本位于：

```text
dist\WTHTMC-onefile\WTHTMC.exe
```

## 摄像头与 FFmpeg

摄像头抓拍依赖 FFmpeg 的 DirectShow 输入。

如果程序没有自动找到 FFmpeg，可以在界面里设置 `ffmpeg.exe` 路径。常见问题：

- 摄像头被其他软件占用：程序仍会保存屏幕截图，并在日志中记录摄像头错误。
- 没有 FFmpeg：屏幕截图可用，摄像头抓拍不可用。
- 摄像头名称变化：点击 `刷新` 重新选择。

## 设备过滤说明

推荐流程是先做 `远程校准`，让程序识别你当前使用的 UU 远程输入设备。

如果 UU 远程操作仍然触发抓拍：

1. 停止监测。
2. 重新点击 `远程校准`。
3. 按提示完整做一遍鼠标移动、左右键、滚轮、键盘输入和拖拽。
4. 查看证据目录下的 `calibration\remote_*.txt`，确认校准时捕获到的设备名。

如果电脑旁边的真实鼠标/键盘被误忽略，可以在设备过滤列表里选中它并点击 `设为触发`。

## 限制

- 程序不能阻止别人通过任务管理器强制结束进程。
- 后台隐藏只是隐藏窗口和任务栏按钮，不做系统级伪装或进程隐藏。
- Raw Input 设备名由 Windows 和驱动提供，不同远程控制软件或驱动版本可能表现不同。
- 摄像头抓拍速度受摄像头和 FFmpeg 启动速度影响。

## 友情链接
- LINUX DO — 新的理想型社区