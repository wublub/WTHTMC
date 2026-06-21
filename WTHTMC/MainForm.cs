using System.Diagnostics;

namespace WTHTMC;

internal sealed class MainForm : Form
{
    private readonly ConfigStore _configStore;
    private readonly AppConfig _config;
    private readonly RawInputMonitor _rawInputMonitor;
    private readonly CaptureService _captureService;
    private readonly NotifyIcon _notifyIcon;
    private readonly List<DeviceInputEvent> _recentEvents = new();

    private readonly Label _stateLabel = new();
    private readonly Label _detailLabel = new();
    private readonly Label _captureCountLabel = new();
    private readonly Label _lastInputLabel = new();
    private readonly Label _folderLabel = new();
    private readonly Label _cameraStatusLabel = new();
    private readonly Label _hotKeyLabel = new();
    private readonly ListView _deviceList = new();
    private readonly ComboBox _cameraCombo = new();
    private readonly TextBox _ffmpegBox = new();
    private readonly TextBox _evidenceBox = new();
    private readonly CheckBox _hideToTrayBox = new();
    private readonly CheckBox _startupBox = new();
    private readonly CheckBox _scheduleBox = new();
    private readonly DateTimePicker _scheduleStartPicker = new();
    private readonly DateTimePicker _scheduleEndPicker = new();
    private readonly Button _startButton;
    private readonly Button _stopButton;
    private readonly Button _hideButton;
    private readonly System.Windows.Forms.Timer _automationTimer = new();
    private readonly RuntimeStateStore _runtimeStateStore;

    private readonly bool _launchedFromStartup;
    private HashSet<string>? _remoteCalibrationKeys;
    private HashSet<string>? _localCalibrationKeys;
    private string? _selectedDeviceKey;
    private bool _monitoring;
    private bool _allowClose;
    private bool _loadingConfigToUi;
    private DateTimeOffset _lastScheduleStartAttempt = DateTimeOffset.MinValue;
    private bool _toggleMonitoringHotKeyRegistered;
    private bool _toggleVisibilityHotKeyRegistered;

    public MainForm(ConfigStore configStore, AppConfig config, bool launchedFromStartup = false)
    {
        _configStore = configStore;
        _config = config;
        _launchedFromStartup = launchedFromStartup;
        _rawInputMonitor = new RawInputMonitor();
        _captureService = new CaptureService(_config);
        _notifyIcon = CreateNotifyIcon();
        _runtimeStateStore = new RuntimeStateStore(_configStore.RuntimeStatePath);

        Text = $"{AppIdentity.Name} 本机键鼠监测";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(980, 790);
        ClientSize = new Size(1040, 830);
        BackColor = Theme.Background;
        ForeColor = Theme.Text;
        Font = Theme.UiFont;

        _startButton = Theme.CreateButton("开始监测", Theme.Success);
        _stopButton = Theme.CreateButton("停止监测", Theme.Danger);
        _hideButton = Theme.CreateButton("后台隐藏", Theme.MutedSurface);

        BuildLayout();
        WireEvents();
        LoadConfigToUi();
        UpdateState(false, "未监测", "请先做一次远程校准；之后只忽略你的 UU 远程输入，其他设备全部触发。");
        CheckUnexpectedExit();
        ApplyScheduleAutomation();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (_launchedFromStartup)
        {
            BeginInvoke(HideToTray);
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        RegisterHotKeys();
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        UnregisterHotKeys();
        base.OnHandleDestroyed(e);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_allowClose)
        {
            EnsureVisibleForPassword();
            if (PasswordDialog.Confirm(this, _config, "退出程序需要密码"))
            {
                _allowClose = true;
                e.Cancel = false;
            }
            else
            {
                e.Cancel = true;
            }
        }

        if (!e.Cancel && (_monitoring || _captureService.IsCapturing))
        {
            _runtimeStateStore.MarkMonitoringStopped("exit");
        }

        base.OnFormClosing(e);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (WindowState == FormWindowState.Minimized)
        {
            HideToTray();
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == GlobalHotKey.WmHotKey)
        {
            HandleHotKey(m.WParam.ToInt32());
            return;
        }

        base.WndProc(ref m);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _configStore.Save(_config);
            _automationTimer.Dispose();
            _captureService.Dispose();
            _rawInputMonitor.Dispose();
            _notifyIcon.Dispose();
        }

        base.Dispose(disposing);
    }

    private void BuildLayout()
    {
        var header = new Label
        {
            Text = AppIdentity.Name,
            Location = new Point(28, 22),
            Size = new Size(240, 38),
            Font = new Font("Microsoft YaHei UI", 20F, FontStyle.Bold),
            ForeColor = Theme.Text
        };

        var subHeader = new Label
        {
            Text = "离开电脑后，监测本机键盘和鼠标；本机操作立即抓拍，连续操作按 5 秒间隔节流。",
            Location = new Point(30, 62),
            Size = new Size(760, 26),
            ForeColor = Theme.SubtleText
        };

        _startButton.Location = new Point(806, 32);
        _stopButton.Location = new Point(910, 32);
        _stopButton.Enabled = false;
        _startButton.Click += (_, _) => StartMonitoring();
        _stopButton.Click += (_, _) => StopMonitoringWithPassword();
        _hideButton.Location = new Point(700, 32);
        _hideButton.Click += (_, _) => HideToTray();

        Controls.AddRange(new Control[] { header, subHeader, _hideButton, _startButton, _stopButton });

        BuildStatusCard();
        BuildSettingsCard();
        BuildDeviceCard();
    }

    private void BuildStatusCard()
    {
        var card = Theme.CreateCard(28, 108, 984, 164);
        Controls.Add(card);

        var title = SectionLabel("监测状态", 22, 18);
        _stateLabel.Location = new Point(22, 48);
        _stateLabel.Size = new Size(260, 42);
        _stateLabel.Font = Theme.MetricFont;
        _stateLabel.ForeColor = Theme.Warning;

        _detailLabel.Location = new Point(24, 96);
        _detailLabel.Size = new Size(540, 44);
        _detailLabel.ForeColor = Theme.SubtleText;

        var countTitle = SmallMuted("抓拍次数", 632, 28, 120);
        _captureCountLabel.Location = new Point(632, 52);
        _captureCountLabel.Size = new Size(110, 44);
        _captureCountLabel.Font = Theme.MetricFont;
        _captureCountLabel.Text = "0";

        var lastTitle = SmallMuted("最近输入", 770, 28, 150);
        _lastInputLabel.Location = new Point(770, 54);
        _lastInputLabel.Size = new Size(184, 70);
        _lastInputLabel.ForeColor = Theme.SubtleText;
        _lastInputLabel.Text = "暂无";

        card.Controls.AddRange(new Control[]
        {
            title, _stateLabel, _detailLabel, countTitle, _captureCountLabel, lastTitle, _lastInputLabel
        });
    }

    private void BuildSettingsCard()
    {
        var card = Theme.CreateCard(28, 292, 984, 238);
        Controls.Add(card);

        var title = SectionLabel("抓拍与密码", 22, 16);

        var folderLabel = SmallMuted("证据保存目录", 24, 54, 120);
        _evidenceBox.Location = new Point(24, 78);
        _evidenceBox.Size = new Size(525, 30);
        _evidenceBox.BackColor = Theme.Background;
        _evidenceBox.ForeColor = Theme.Text;
        _evidenceBox.BorderStyle = BorderStyle.FixedSingle;

        var browseButton = Theme.CreateButton("选择", Theme.MutedSurface);
        browseButton.Location = new Point(560, 76);
        browseButton.Click += (_, _) => BrowseEvidenceFolder();

        var openButton = Theme.CreateButton("打开目录", Theme.MutedSurface);
        openButton.Location = new Point(660, 76);
        openButton.Click += (_, _) => OpenEvidenceFolder();

        _folderLabel.Location = new Point(24, 116);
        _folderLabel.Size = new Size(720, 28);
        _folderLabel.ForeColor = Theme.SubtleText;

        var passwordButton = Theme.CreateButton("修改密码", Theme.MutedSurface);
        passwordButton.Location = new Point(782, 76);
        passwordButton.Click += (_, _) => ChangePassword();

        var testButton = Theme.CreateButton("测试抓拍", Theme.Accent);
        testButton.Location = new Point(882, 76);
        testButton.Click += async (_, _) => await TestCaptureAsync();

        var scheduleLabel = SmallMuted("自动监测", 24, 148, 90);

        _scheduleBox.Location = new Point(100, 146);
        _scheduleBox.Size = new Size(70, 24);
        _scheduleBox.Text = "启用";
        _scheduleBox.ForeColor = Theme.SubtleText;
        _scheduleBox.BackColor = Theme.Surface;
        _scheduleBox.CheckedChanged += (_, _) => ChangeScheduleEnabledFromUi();

        var startLabel = SmallMuted("开始", 190, 148, 42);
        _scheduleStartPicker.Location = new Point(232, 144);
        _scheduleStartPicker.Size = new Size(92, 30);
        ConfigureTimePicker(_scheduleStartPicker);
        _scheduleStartPicker.ValueChanged += (_, _) => SaveScheduleFromUi();

        var endLabel = SmallMuted("结束", 344, 148, 42);
        _scheduleEndPicker.Location = new Point(386, 144);
        _scheduleEndPicker.Size = new Size(92, 30);
        ConfigureTimePicker(_scheduleEndPicker);
        _scheduleEndPicker.ValueChanged += (_, _) => SaveScheduleFromUi();

        _hideToTrayBox.Location = new Point(646, 122);
        _hideToTrayBox.Size = new Size(210, 24);
        _hideToTrayBox.Text = "开始监测后自动后台隐藏";
        _hideToTrayBox.ForeColor = Theme.SubtleText;
        _hideToTrayBox.BackColor = Theme.Surface;
        _hideToTrayBox.CheckedChanged += (_, _) =>
        {
            if (!_loadingConfigToUi)
            {
                SaveConfigFromUi();
            }
        };

        _startupBox.Location = new Point(646, 146);
        _startupBox.Size = new Size(210, 24);
        _startupBox.Text = "开机启动并隐藏到托盘";
        _startupBox.ForeColor = Theme.SubtleText;
        _startupBox.BackColor = Theme.Surface;
        _startupBox.CheckedChanged += (_, _) => ChangeStartupSettingFromUi();

        _hotKeyLabel.Location = new Point(24, 204);
        _hotKeyLabel.Size = new Size(920, 24);
        _hotKeyLabel.ForeColor = Theme.SubtleText;
        _hotKeyLabel.Text = HotKeyHelpText();

        card.Controls.AddRange(new Control[]
        {
            title, folderLabel, _evidenceBox, browseButton, openButton, _folderLabel,
            passwordButton, testButton, scheduleLabel, _scheduleBox, startLabel, _scheduleStartPicker,
            endLabel, _scheduleEndPicker, _hideToTrayBox, _startupBox, _hotKeyLabel
        });
    }

    private void BuildDeviceCard()
    {
        var card = Theme.CreateCard(28, 550, 984, 244);
        Controls.Add(card);

        var title = SectionLabel("设备过滤", 22, 14);
        var hint = new Label
        {
            Text = "远程白名单模式：先识别你的 UU 远程输入，除此之外所有其他设备都视为旁人操作。",
            Location = new Point(120, 18),
            Size = new Size(640, 24),
            ForeColor = Theme.SubtleText
        };

        _deviceList.Location = new Point(24, 50);
        _deviceList.Size = new Size(600, 170);
        _deviceList.View = View.Details;
        _deviceList.FullRowSelect = true;
        _deviceList.HideSelection = false;
        _deviceList.MultiSelect = false;
        _deviceList.GridLines = false;
        _deviceList.BackColor = Theme.Background;
        _deviceList.ForeColor = Theme.Text;
        _deviceList.BorderStyle = BorderStyle.FixedSingle;
        _deviceList.Columns.Add("时间", 78);
        _deviceList.Columns.Add("类型", 56);
        _deviceList.Columns.Add("状态", 76);
        _deviceList.Columns.Add("设备名", 382);
        _deviceList.SelectedIndexChanged += (_, _) =>
        {
            if (_deviceList.SelectedItems.Count > 0 &&
                _deviceList.SelectedItems[0].Tag is string deviceName)
            {
                _selectedDeviceKey = _config.NormalizeDeviceKey(deviceName);
            }
        };
        _deviceList.MouseDown += (_, e) =>
        {
            var item = _deviceList.GetItemAt(e.X, e.Y);
            if (item is not null)
            {
                item.Selected = true;
                item.Focused = true;
                if (item.Tag is string deviceName)
                {
                    _selectedDeviceKey = _config.NormalizeDeviceKey(deviceName);
                }
            }
        };
        _deviceList.DoubleClick += (_, _) => ToggleSelectedDevice();

        var ignoreButton = Theme.CreateButton("忽略选中", Theme.Warning);
        ignoreButton.Location = new Point(646, 54);
        ignoreButton.Click += (_, _) => IgnoreSelectedDevice();

        var triggerButton = Theme.CreateButton("设为触发", Theme.Success);
        triggerButton.Location = new Point(746, 54);
        triggerButton.Click += (_, _) => UnignoreSelectedDevice();

        var remoteCalibrateButton = Theme.CreateButton("远程校准", Theme.Accent);
        remoteCalibrateButton.Location = new Point(846, 54);
        remoteCalibrateButton.Click += async (_, _) => await StartRemoteCalibrationAsync();

        var localCalibrateButton = Theme.CreateButton("本机校准", Theme.MutedSurface);
        localCalibrateButton.Location = new Point(746, 96);
        localCalibrateButton.Click += async (_, _) => await StartLocalCalibrationAsync();

        var clearButton = Theme.CreateButton("清空列表", Theme.MutedSurface);
        clearButton.Location = new Point(646, 96);
        clearButton.Click += (_, _) =>
        {
            _recentEvents.Clear();
            RefreshDeviceList();
        };

        var cameraLabel = SmallMuted("摄像头", 646, 142, 100);
        _cameraCombo.Location = new Point(646, 166);
        _cameraCombo.Size = new Size(220, 30);
        _cameraCombo.DropDownStyle = ComboBoxStyle.DropDownList;
        _cameraCombo.BackColor = Theme.Background;
        _cameraCombo.ForeColor = Theme.Text;

        var refreshCameraButton = Theme.CreateButton("刷新", Theme.MutedSurface);
        refreshCameraButton.Location = new Point(876, 164);
        refreshCameraButton.Click += async (_, _) => await RefreshCamerasAsync();

        _cameraStatusLabel.Location = new Point(646, 202);
        _cameraStatusLabel.Size = new Size(310, 24);
        _cameraStatusLabel.ForeColor = Theme.SubtleText;

        card.Controls.AddRange(new Control[]
        {
            title, hint, _deviceList, ignoreButton, triggerButton, remoteCalibrateButton, localCalibrateButton, clearButton,
            cameraLabel, _cameraCombo, refreshCameraButton, _cameraStatusLabel
        });
    }

    private void WireEvents()
    {
        _rawInputMonitor.InputReceived += (_, e) => BeginInvoke(() => HandleRawInput(e));
        _captureService.CaptureCompleted += (_, e) => BeginInvoke(() =>
        {
            _captureCountLabel.Text = e.CaptureCount.ToString();
            var cameraText = e.CameraPath is null ? $"摄像头：{e.CameraError}" : $"摄像头：{Path.GetFileName(e.CameraPath)}";
            _detailLabel.Text = $"最近保存：{Path.GetFileName(e.ScreenPath ?? "")}  {cameraText}";
            _folderLabel.Text = e.Folder;
        });
        _captureService.StatusChanged += (_, e) => BeginInvoke(() =>
        {
            _detailLabel.Text = e.StatusText;
            _folderLabel.Text = e.Folder ?? _config.EvidenceRoot;
        });
        _cameraCombo.SelectedIndexChanged += (_, _) =>
        {
            if (_cameraCombo.SelectedItem is string camera && !string.IsNullOrWhiteSpace(camera))
            {
                _config.CameraDeviceName = camera;
                SaveConfigFromUi();
            }
        };
        _automationTimer.Interval = 30_000;
        _automationTimer.Tick += (_, _) => RunAutomationTick();
        _automationTimer.Start();
    }

    private NotifyIcon CreateNotifyIcon()
    {
        var icon = new NotifyIcon
        {
            Icon = SystemIcons.Shield,
            Text = AppIdentity.Name,
            Visible = false
        };

        var menu = new ContextMenuStrip();
        menu.Items.Add("显示", null, (_, _) => ShowFromTray());
        menu.Items.Add("隐藏", null, (_, _) => HideToTray());
        menu.Items.Add("开始监测", null, (_, _) => StartMonitoring());
        menu.Items.Add("停止监测", null, (_, _) => StopMonitoringWithPassword());
        menu.Items.Add("退出", null, (_, _) =>
        {
            EnsureVisibleForPassword();
            if (PasswordDialog.Confirm(this, _config, "退出程序需要密码"))
            {
                _allowClose = true;
                Close();
            }
        });
        icon.ContextMenuStrip = menu;
        icon.DoubleClick += (_, _) => ShowFromTray();
        return icon;
    }

    private bool StartMonitoring(string reason = "manual")
    {
        if (_monitoring)
        {
            return true;
        }

        SaveConfigFromUi();
        Directory.CreateDirectory(_config.EvidenceRoot);
        if (_config.RemoteWhitelistMode && _config.IgnoredDeviceKeys.Count == 0)
        {
            UpdateState(false, "未监测", "还没有识别你的 UU 远程输入。请先点“远程校准”，用 UU 远程鼠标和键盘测试一遍。");
            return false;
        }

        if (!_config.RemoteWhitelistMode && _config.TrustedOnlyMode && _config.AllowedDeviceKeys.Count == 0)
        {
            UpdateState(false, "未监测", "还没有信任的本机键鼠。请先点“本机校准”。");
            return false;
        }

        _monitoring = true;
        _startButton.Enabled = false;
        _stopButton.Enabled = true;
        _runtimeStateStore.MarkMonitoringStarted(reason);
        UpdateState(true, "监测中", "你的 UU 远程输入会被忽略；其他键鼠操作会立即抓拍，连续操作最多每 5 秒保存一次。");
        if (_config.HideToTrayWhenMonitoring)
        {
            HideToTray();
        }

        return true;
    }

    private void StopMonitoringWithPassword()
    {
        if (!_monitoring && !_captureService.IsCapturing)
        {
            return;
        }

        EnsureVisibleForPassword();
        if (!PasswordDialog.Confirm(this, _config, "停止监测需要密码"))
        {
            return;
        }

        _monitoring = false;
        _captureService.Stop();
        _startButton.Enabled = true;
        _stopButton.Enabled = false;
        _runtimeStateStore.MarkMonitoringStopped("manual");
        UpdateState(false, "未监测", "监测已停止。");
    }

    private void StopMonitoringAutomatically(string reason, string detail)
    {
        if (!_monitoring && !_captureService.IsCapturing)
        {
            return;
        }

        _monitoring = false;
        _captureService.Stop();
        _startButton.Enabled = true;
        _stopButton.Enabled = false;
        _runtimeStateStore.MarkMonitoringStopped(reason);
        UpdateState(false, "未监测", detail);
    }

    private void HandleRawInput(RawInputDeviceEventArgs raw)
    {
        var calibrationKeys = _remoteCalibrationKeys;
        var localCalibrationKeys = _localCalibrationKeys;
        var ignored = calibrationKeys is not null || _config.ShouldIgnoreInput(raw.DeviceName, raw.LooksRemote);
        if (calibrationKeys is not null)
        {
            var key = _config.NormalizeDeviceKey(raw.DeviceName);
            calibrationKeys.Add(key);
            if (RawInputMonitor.IsKnownUuRemoteDevice(raw.DeviceName))
            {
                _config.IgnoredDeviceKeys.Add(key);
                _config.AllowedDeviceKeys.Remove(key);
            }
        }
        else if (localCalibrationKeys is not null)
        {
            var key = _config.NormalizeDeviceKey(raw.DeviceName);
            localCalibrationKeys.Add(key);
            if (RawInputMonitor.IsKnownUuRemoteDevice(raw.DeviceName))
            {
                _config.IgnoredDeviceKeys.Add(key);
                _config.AllowedDeviceKeys.Remove(key);
                ignored = true;
            }
            else
            {
                _config.AllowedDeviceKeys.Add(key);
                _config.IgnoredDeviceKeys.Remove(key);
                ignored = false;
            }
        }

        var inputEvent = new DeviceInputEvent(DateTimeOffset.Now, raw.Kind, raw.DeviceName, raw.LooksRemote, ignored);
        AddRecentEvent(inputEvent);

        if (calibrationKeys is not null || localCalibrationKeys is not null)
        {
            return;
        }

        if (!_monitoring || ignored)
        {
            return;
        }

        var captured = _captureService.Trigger(inputEvent);
        UpdateState(
            true,
            "已触发",
            captured
                ? "检测到本机键鼠输入，正在立即保存截图和摄像头照片。"
                : "检测到 5 秒内连续输入，已记录事件，本次不重复抓拍。");
    }

    private void AddRecentEvent(DeviceInputEvent inputEvent)
    {
        _recentEvents.RemoveAll(e => e.DeviceKey.Equals(inputEvent.DeviceKey, StringComparison.OrdinalIgnoreCase));
        _recentEvents.Insert(0, inputEvent);
        while (_recentEvents.Count > 20)
        {
            _recentEvents.RemoveAt(_recentEvents.Count - 1);
        }

        _lastInputLabel.Text = $"{inputEvent.Timestamp:HH:mm:ss}\n{inputEvent.KindLabel} / {inputEvent.DispositionLabel}";
        RefreshDeviceList();
    }

    private void RefreshDeviceList()
    {
        var selectedKey = SelectedDeviceKey();
        _deviceList.BeginUpdate();
        _deviceList.Items.Clear();
        foreach (var inputEvent in _recentEvents)
        {
            var ignored = _config.ShouldIgnoreInput(inputEvent.DeviceName, inputEvent.LooksRemote);
            var rowEvent = inputEvent with { IsIgnored = ignored };
            var deviceKey = _config.NormalizeDeviceKey(rowEvent.DeviceName);
            var item = new ListViewItem(rowEvent.Timestamp.ToString("HH:mm:ss"))
            {
                Tag = rowEvent.DeviceName,
                ForeColor = ignored ? Theme.SubtleText : Theme.Text
            };
            item.SubItems.Add(rowEvent.KindLabel);
            item.SubItems.Add(rowEvent.DispositionLabel);
            item.SubItems.Add(rowEvent.DeviceName);
            _deviceList.Items.Add(item);
            if (deviceKey.Equals(selectedKey, StringComparison.OrdinalIgnoreCase))
            {
                item.Selected = true;
                item.Focused = true;
            }
        }
        _deviceList.EndUpdate();
    }

    private void IgnoreSelectedDevice()
    {
        var device = SelectedDeviceName();
        if (device is null)
        {
            _detailLabel.Text = "请先在设备过滤列表里选中一行设备。";
            return;
        }

        if (!PasswordDialog.Confirm(this, _config, "忽略设备会让它不再触发监测，请输入密码"))
        {
            return;
        }

        _config.IgnoredDeviceKeys.Add(_config.NormalizeDeviceKey(device));
        _config.AllowedDeviceKeys.Remove(_config.NormalizeDeviceKey(device));
        _configStore.Save(_config);
        if (_captureService.StopIfTriggeredBy(device))
        {
            _monitoring = false;
            _startButton.Enabled = true;
            _stopButton.Enabled = false;
            _runtimeStateStore.MarkMonitoringStopped("ignored-trigger-device");
            UpdateState(false, "未监测", "已忽略触发设备，并停止当前抓拍。");
        }

        RefreshDeviceList();
    }

    private void UnignoreSelectedDevice()
    {
        var device = SelectedDeviceName();
        if (device is null)
        {
            _detailLabel.Text = "请先在设备过滤列表里选中一行设备。";
            return;
        }

        if (RawInputMonitor.IsKnownUuRemoteDevice(device))
        {
            _config.IgnoredDeviceKeys.Add(_config.NormalizeDeviceKey(device));
            _config.AllowedDeviceKeys.Remove(_config.NormalizeDeviceKey(device));
            _configStore.Save(_config);
            RefreshDeviceList();
            _detailLabel.Text = "这个设备是已识别的 UU/GameViewer 远程输入，保持忽略。";
            return;
        }

        _config.IgnoredDeviceKeys.Remove(_config.NormalizeDeviceKey(device));
        _config.AllowedDeviceKeys.Add(_config.NormalizeDeviceKey(device));
        _configStore.Save(_config);
        RefreshDeviceList();
        _detailLabel.Text = "已设为触发设备。远程白名单模式下，非忽略设备都会触发。";
    }

    private void ToggleSelectedDevice()
    {
        var device = SelectedDeviceName();
        if (device is null)
        {
            _detailLabel.Text = "请先在设备过滤列表里选中一行设备。";
            return;
        }

        if (_config.ShouldIgnoreInput(device, _recentEvents.FirstOrDefault(e =>
                _config.NormalizeDeviceKey(e.DeviceName).Equals(_config.NormalizeDeviceKey(device), StringComparison.OrdinalIgnoreCase))?.LooksRemote ?? false))
        {
            UnignoreSelectedDevice();
        }
        else
        {
            IgnoreSelectedDevice();
        }
    }

    private async Task StartRemoteCalibrationAsync()
    {
        if (_remoteCalibrationKeys is not null)
        {
            return;
        }

        if (!PasswordDialog.Confirm(this, _config, "远程校准会把你接下来用 UU 操作产生的输入加入忽略列表，请输入密码"))
        {
            return;
        }

        _detailLabel.Text = "远程校准将在 3 秒后开始。请只使用 UU 远程鼠标和键盘，不要让电脑旁边的人碰设备。";
        await Task.Delay(TimeSpan.FromSeconds(3));

        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _remoteCalibrationKeys = keys;
        try
        {
            var prompts = new[]
            {
                "移动鼠标画小圈",
                "单击左键两次",
                "单击右键一次",
                "滚动鼠标滚轮",
                "按几个普通键，比如 abc",
                "按一次 Enter 或空格",
                "再拖动鼠标几秒"
            };

            foreach (var prompt in prompts)
            {
                _detailLabel.Text = $"远程校准中：请用 UU 远程{prompt}。";
                await Task.Delay(TimeSpan.FromSeconds(4));
            }
        }
        finally
        {
            _remoteCalibrationKeys = null;
        }

        _config.RemoteWhitelistMode = true;
        _config.TrustedOnlyMode = false;
        _configStore.Save(_config);
        WriteRemoteCalibrationReport(keys);
        RefreshDeviceList();
        _detailLabel.Text = keys.Count == 0
            ? "远程校准完成：没有检测到 Raw Input 设备。已启用远程白名单模式；若之后 UU 触发，请再次校准。"
            : $"远程校准完成：已忽略 {keys.Count} 个 UU 远程输入设备。其他所有设备都会触发。";
    }

    private void WriteRemoteCalibrationReport(HashSet<string> calibratedKeys)
    {
        var reportDirectory = Path.Combine(_config.EvidenceRoot, "calibration");
        Directory.CreateDirectory(reportDirectory);
        var reportPath = Path.Combine(reportDirectory, $"remote_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
        var lines = new List<string>
        {
            $"Remote calibration: {DateTime.Now:yyyy-MM-dd HH:mm:ss}",
            $"Mode: RemoteWhitelistMode={_config.RemoteWhitelistMode}, TrustedOnlyMode={_config.TrustedOnlyMode}",
            $"Captured remote keys: {calibratedKeys.Count}",
            ""
        };

        foreach (var key in calibratedKeys.OrderBy(key => key, StringComparer.OrdinalIgnoreCase))
        {
            lines.Add(key);
        }

        lines.Add("");
        lines.Add("Recent input rows:");
        foreach (var inputEvent in _recentEvents.Take(20))
        {
            lines.Add($"{inputEvent.Timestamp:HH:mm:ss.fff}\t{inputEvent.KindLabel}\t{inputEvent.DispositionLabel}\t{inputEvent.DeviceName}");
        }

        File.WriteAllLines(reportPath, lines);
    }

    private async Task StartLocalCalibrationAsync()
    {
        if (_localCalibrationKeys is not null)
        {
            return;
        }

        if (!PasswordDialog.Confirm(this, _config, "本机校准会信任接下来检测到的本机键鼠，请输入密码"))
        {
            return;
        }

        _detailLabel.Text = "本机校准将在 3 秒后开始，请使用电脑旁边的真实键盘或鼠标。";
        await Task.Delay(TimeSpan.FromSeconds(3));

        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _localCalibrationKeys = keys;
        try
        {
            for (var seconds = 10; seconds > 0; seconds--)
            {
                _detailLabel.Text = $"本机校准中：请移动电脑旁边的鼠标或按一下本机键盘，剩余 {seconds} 秒。";
                await Task.Delay(TimeSpan.FromSeconds(1));
            }
        }
        finally
        {
            _localCalibrationKeys = null;
        }

        _config.SanitizeDeviceRules();
        _config.RemoteWhitelistMode = false;
        _config.TrustedOnlyMode = true;
        _configStore.Save(_config);
        RefreshDeviceList();
        _detailLabel.Text = keys.Count == 0
            ? "本机校准完成：没有检测到本机 Raw Input 设备。"
            : $"本机校准完成：已处理 {keys.Count} 个输入设备，远程特征设备不会被信任。";
    }

    private string? SelectedDeviceName()
    {
        if (_deviceList.SelectedItems.Count == 0)
        {
            var selectedKey = SelectedDeviceKey();
            return _recentEvents.FirstOrDefault(e =>
                _config.NormalizeDeviceKey(e.DeviceName).Equals(selectedKey, StringComparison.OrdinalIgnoreCase))?.DeviceName;
        }

        return _deviceList.SelectedItems[0].Tag as string;
    }

    private string? SelectedDeviceKey()
    {
        if (_deviceList.SelectedItems.Count > 0 &&
            _deviceList.SelectedItems[0].Tag is string deviceName)
        {
            _selectedDeviceKey = _config.NormalizeDeviceKey(deviceName);
        }

        return _selectedDeviceKey;
    }

    private void BrowseEvidenceFolder()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "选择截图和摄像头照片保存目录",
            SelectedPath = Directory.Exists(_evidenceBox.Text) ? _evidenceBox.Text : _config.EvidenceRoot,
            UseDescriptionForTitle = true
        };

        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            _evidenceBox.Text = dialog.SelectedPath;
            SaveConfigFromUi();
            _folderLabel.Text = _config.EvidenceRoot;
        }
    }

    private void OpenEvidenceFolder()
    {
        SaveConfigFromUi();
        Directory.CreateDirectory(_config.EvidenceRoot);
        Process.Start(new ProcessStartInfo
        {
            FileName = _config.EvidenceRoot,
            UseShellExecute = true
        });
    }

    private void ChangePassword()
    {
        if (!PasswordDialog.Confirm(this, _config, "修改密码前请先输入旧密码"))
        {
            return;
        }

        var newPassword = PasswordSetupForm.RequestNewPassword(this);
        if (string.IsNullOrWhiteSpace(newPassword))
        {
            return;
        }

        _config.SetPassword(newPassword);
        _configStore.Save(_config);
    }

    private async Task TestCaptureAsync()
    {
        SaveConfigFromUi();
        _detailLabel.Text = "正在测试抓拍...";
        await _captureService.CaptureOnceAsync("test");
    }

    private async Task RefreshCamerasAsync()
    {
        SaveConfigFromUi();
        _cameraStatusLabel.Text = "正在刷新摄像头...";
        var devices = await _captureService.ListCameraDevicesAsync();
        _cameraCombo.Items.Clear();
        foreach (var device in devices)
        {
            _cameraCombo.Items.Add(device);
        }

        if (devices.Count == 0)
        {
            _cameraStatusLabel.Text = string.IsNullOrWhiteSpace(_config.FfmpegPath)
                ? "未找到 ffmpeg.exe。"
                : "未找到摄像头。";
            return;
        }

        var selected = devices.FirstOrDefault(d => d.Equals(_config.CameraDeviceName, StringComparison.OrdinalIgnoreCase))
                       ?? devices[0];
        _cameraCombo.SelectedItem = selected;
        _config.CameraDeviceName = selected;
        _cameraStatusLabel.Text = $"已找到 {devices.Count} 个摄像头。";
        _configStore.Save(_config);
    }

    private void LoadConfigToUi()
    {
        _loadingConfigToUi = true;
        try
        {
            _evidenceBox.Text = _config.EvidenceRoot;
            _ffmpegBox.Text = _config.FfmpegPath ?? "";
            _hideToTrayBox.Checked = _config.HideToTrayWhenMonitoring;
            _startupBox.Checked = _config.StartWithWindows || StartupManager.IsEnabled();
            _scheduleBox.Checked = _config.UseMonitoringSchedule;
            _scheduleStartPicker.Value = DateTime.Today.Add(ParseScheduleTime(_config.ScheduleStartTime, new TimeOnly(22, 0)).ToTimeSpan());
            _scheduleEndPicker.Value = DateTime.Today.Add(ParseScheduleTime(_config.ScheduleEndTime, new TimeOnly(7, 0)).ToTimeSpan());
            _config.StartWithWindows = _startupBox.Checked;
        }
        finally
        {
            _loadingConfigToUi = false;
        }

        _folderLabel.Text = _config.EvidenceRoot;
        _cameraStatusLabel.Text = string.IsNullOrWhiteSpace(_config.FfmpegPath)
            ? "未找到 ffmpeg.exe，摄像头抓拍不可用。"
            : $"ffmpeg: {_config.FfmpegPath}";
        _ = RefreshCamerasAsync();
    }

    private void SaveConfigFromUi()
    {
        _config.EvidenceRoot = string.IsNullOrWhiteSpace(_evidenceBox.Text)
            ? AppConfig.CreateDefault().EvidenceRoot
            : _evidenceBox.Text.Trim();
        if (!string.IsNullOrWhiteSpace(_ffmpegBox.Text))
        {
            _config.FfmpegPath = _ffmpegBox.Text.Trim();
        }

        _config.CaptureIntervalSeconds = 5;
        _config.HideToTrayWhenMonitoring = _hideToTrayBox.Checked;
        _config.StartWithWindows = _startupBox.Checked;
        _config.UseMonitoringSchedule = _scheduleBox.Checked;
        _config.ScheduleStartTime = TimeOnly.FromDateTime(_scheduleStartPicker.Value).ToString("HH:mm");
        _config.ScheduleEndTime = TimeOnly.FromDateTime(_scheduleEndPicker.Value).ToString("HH:mm");
        _configStore.Save(_config);
    }

    private void SaveScheduleFromUi()
    {
        if (_loadingConfigToUi)
        {
            return;
        }

        SaveConfigFromUi();
        ApplyScheduleAutomation();
    }

    private void ChangeScheduleEnabledFromUi()
    {
        if (_loadingConfigToUi)
        {
            return;
        }

        var enable = _scheduleBox.Checked;
        if (!enable && !PasswordDialog.Confirm(this, _config, "关闭定时自动监测需要密码"))
        {
            SetScheduleBoxChecked(true);
            return;
        }

        SaveConfigFromUi();
        _detailLabel.Text = enable
            ? "已开启定时自动监测。到达时间范围会自动开始，离开时间范围会自动停止。"
            : "已关闭定时自动监测。";
        ApplyScheduleAutomation();
    }

    private void SetScheduleBoxChecked(bool value)
    {
        _loadingConfigToUi = true;
        try
        {
            _scheduleBox.Checked = value;
        }
        finally
        {
            _loadingConfigToUi = false;
        }
    }

    private void RunAutomationTick()
    {
        if (_monitoring)
        {
            _runtimeStateStore.MarkHeartbeat();
        }

        ApplyScheduleAutomation();
    }

    private void ApplyScheduleAutomation()
    {
        if (!_config.UseMonitoringSchedule)
        {
            return;
        }

        var now = DateTimeOffset.Now;
        var withinRange = IsWithinSchedule(TimeOnly.FromDateTime(now.DateTime));
        if (withinRange)
        {
            if (_monitoring)
            {
                return;
            }

            if (now - _lastScheduleStartAttempt < TimeSpan.FromMinutes(1))
            {
                return;
            }

            _lastScheduleStartAttempt = now;
            StartMonitoring("schedule");
            return;
        }

        StopMonitoringAutomatically("schedule", "已离开定时自动监测时间范围，监测已自动关闭。");
    }

    private bool IsWithinSchedule(TimeOnly now)
    {
        var start = ParseScheduleTime(_config.ScheduleStartTime, new TimeOnly(22, 0));
        var end = ParseScheduleTime(_config.ScheduleEndTime, new TimeOnly(7, 0));
        if (start == end)
        {
            return true;
        }

        return start < end
            ? now >= start && now < end
            : now >= start || now < end;
    }

    private void CheckUnexpectedExit()
    {
        var state = _runtimeStateStore.Load();
        if (!state.MonitoringActive)
        {
            return;
        }

        var message =
            $"检测到上次监测可能被强制结束。LastStartedAt={state.LastStartedAt:yyyy-MM-dd HH:mm:ss zzz}; LastHeartbeatAt={state.LastHeartbeatAt:yyyy-MM-dd HH:mm:ss zzz}";
        try
        {
            Directory.CreateDirectory(_config.EvidenceRoot);
            File.AppendAllText(
                Path.Combine(_config.EvidenceRoot, "tamper.log"),
                $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}\t{message}{Environment.NewLine}");
            _detailLabel.Text = "检测到上次监测可能被强制结束，已记录到 tamper.log。";
        }
        catch (Exception ex)
        {
            _detailLabel.Text = $"检测到上次监测可能被强制结束，但写入 tamper.log 失败：{ex.Message}";
        }

        _runtimeStateStore.MarkUnexpectedExitHandled();
    }

    private void ChangeStartupSettingFromUi()
    {
        if (_loadingConfigToUi)
        {
            return;
        }

        var enable = _startupBox.Checked;
        if (!enable && !PasswordDialog.Confirm(this, _config, "关闭开机启动需要密码"))
        {
            SetStartupBoxChecked(true);
            return;
        }

        if (!StartupManager.SetEnabled(enable, out var error))
        {
            SetStartupBoxChecked(!enable);
            _detailLabel.Text = $"开机启动设置失败：{error}";
            return;
        }

        _config.StartWithWindows = enable;
        _configStore.Save(_config);
        _detailLabel.Text = enable
            ? "已开启开机启动；下次登录 Windows 后会自动隐藏到托盘。"
            : "已关闭开机启动。";
    }

    private void SetStartupBoxChecked(bool value)
    {
        _loadingConfigToUi = true;
        try
        {
            _startupBox.Checked = value;
        }
        finally
        {
            _loadingConfigToUi = false;
        }
    }

    private void UpdateState(bool active, string state, string detail)
    {
        _stateLabel.Text = state;
        _stateLabel.ForeColor = state == "已触发"
            ? Theme.Danger
            : active ? Theme.Success : Theme.Warning;
        _detailLabel.Text = detail;
        _notifyIcon.Text = active ? $"{AppIdentity.Name}：监测中" : $"{AppIdentity.Name}：未监测";
    }

    private void ShowFromTray()
    {
        ShowInTaskbar = true;
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    private void HideToTray()
    {
        _notifyIcon.Visible = true;
        ShowInTaskbar = false;
        Hide();
    }

    private void EnsureVisibleForPassword()
    {
        if (!Visible || WindowState == FormWindowState.Minimized)
        {
            ShowFromTray();
        }
    }

    private void RegisterHotKeys()
    {
        if (!_toggleMonitoringHotKeyRegistered)
        {
            _toggleMonitoringHotKeyRegistered = GlobalHotKey.Register(Handle, GlobalHotKey.ToggleMonitoringId, Keys.M, out _);
        }

        if (!_toggleVisibilityHotKeyRegistered)
        {
            _toggleVisibilityHotKeyRegistered = GlobalHotKey.Register(Handle, GlobalHotKey.ToggleVisibilityId, Keys.H, out _);
        }

        _hotKeyLabel.Text = HotKeyHelpText();
    }

    private void UnregisterHotKeys()
    {
        if (_toggleMonitoringHotKeyRegistered)
        {
            GlobalHotKey.Unregister(Handle, GlobalHotKey.ToggleMonitoringId);
            _toggleMonitoringHotKeyRegistered = false;
        }

        if (_toggleVisibilityHotKeyRegistered)
        {
            GlobalHotKey.Unregister(Handle, GlobalHotKey.ToggleVisibilityId);
            _toggleVisibilityHotKeyRegistered = false;
        }
    }

    private void HandleHotKey(int hotKeyId)
    {
        if (hotKeyId == GlobalHotKey.ToggleMonitoringId)
        {
            if (_monitoring || _captureService.IsCapturing)
            {
                StopMonitoringWithPassword();
            }
            else
            {
                var wasHidden = !Visible || WindowState == FormWindowState.Minimized;
                StartMonitoring();
                if (!_monitoring && wasHidden)
                {
                    ShowFromTray();
                }
            }

            return;
        }

        if (hotKeyId == GlobalHotKey.ToggleVisibilityId)
        {
            if (Visible && WindowState != FormWindowState.Minimized)
            {
                HideToTray();
            }
            else
            {
                ShowFromTray();
            }
        }
    }

    private string HotKeyHelpText()
    {
        var monitoringStatus = _toggleMonitoringHotKeyRegistered ? "可用" : "注册失败，可能被占用";
        var visibilityStatus = _toggleVisibilityHotKeyRegistered ? "可用" : "注册失败，可能被占用";
        return $"快捷键：{GlobalHotKey.ToggleMonitoringText} 开始/停止监测（{monitoringStatus}）；{GlobalHotKey.ToggleVisibilityText} 呼出/隐藏（{visibilityStatus}）。";
    }

    private static void ConfigureTimePicker(DateTimePicker picker)
    {
        picker.Format = DateTimePickerFormat.Custom;
        picker.CustomFormat = "HH:mm";
        picker.ShowUpDown = true;
        picker.CalendarForeColor = Theme.Text;
        picker.CalendarMonthBackground = Theme.Surface;
    }

    private static TimeOnly ParseScheduleTime(string? value, TimeOnly fallback)
    {
        return TimeOnly.TryParse(value, out var parsed) ? parsed : fallback;
    }

    private static Label SectionLabel(string text, int x, int y)
    {
        return new Label
        {
            Text = text,
            Location = new Point(x, y),
            Size = new Size(140, 28),
            Font = Theme.SectionFont,
            ForeColor = Theme.Text
        };
    }

    private static Label SmallMuted(string text, int x, int y, int width)
    {
        return new Label
        {
            Text = text,
            Location = new Point(x, y),
            Size = new Size(width, 22),
            ForeColor = Theme.SubtleText
        };
    }
}
