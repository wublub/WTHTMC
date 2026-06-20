using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text;
using System.Text.RegularExpressions;

namespace WTHTMC;

internal sealed class CaptureService : IDisposable
{
    private readonly AppConfig _config;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _captureLock = new(1, 1);
    private string? _activeSessionDirectory;
    private string? _triggerDeviceKey;
    private DateTimeOffset _lastCaptureStartedAt = DateTimeOffset.MinValue;
    private int _captureCount;
    private bool _disposed;

    public event EventHandler<CaptureStatusEventArgs>? StatusChanged;
    public event EventHandler<CaptureCompletedEventArgs>? CaptureCompleted;

    public CaptureService(AppConfig config)
    {
        _config = config;
    }

    public bool IsCapturing { get; private set; }
    public string? ActiveSessionDirectory => _activeSessionDirectory;
    public int CaptureCount => _captureCount;

    public bool Trigger(DeviceInputEvent inputEvent)
    {
        var shouldCapture = false;
        lock (_gate)
        {
            var newSession = false;
            if (!IsCapturing)
            {
                IsCapturing = true;
                _captureCount = 0;
                _triggerDeviceKey = _config.NormalizeDeviceKey(inputEvent.DeviceName);
                _activeSessionDirectory = CreateSessionDirectory();
                _lastCaptureStartedAt = DateTimeOffset.MinValue;
                newSession = true;
            }

            var now = DateTimeOffset.Now;
            var interval = TimeSpan.FromSeconds(Math.Max(1, _config.CaptureIntervalSeconds));
            shouldCapture = now - _lastCaptureStartedAt >= interval;
            if (shouldCapture)
            {
                _lastCaptureStartedAt = now;
            }

            var action = newSession ? "TRIGGER" : "INPUT";
            AppendEventLog(inputEvent, shouldCapture ? $"{action}_CAPTURE" : $"{action}_THROTTLED");
            RaiseStatus(
                shouldCapture ? "检测到本机输入，正在抓拍" : "检测到连续输入，已按 5 秒间隔节流",
                _activeSessionDirectory);
        }

        if (shouldCapture)
        {
            _ = CaptureOnceAsync("input");
        }

        return shouldCapture;
    }

    public void Stop()
    {
        lock (_gate)
        {
            IsCapturing = false;
            _triggerDeviceKey = null;
            _lastCaptureStartedAt = DateTimeOffset.MinValue;
            RaiseStatus("抓拍已停止", _activeSessionDirectory);
        }
    }

    public bool StopIfTriggeredBy(string? deviceName)
    {
        lock (_gate)
        {
            if (!IsCapturing || _triggerDeviceKey is null)
            {
                return false;
            }

            if (!_triggerDeviceKey.Equals(_config.NormalizeDeviceKey(deviceName), StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            IsCapturing = false;
            _triggerDeviceKey = null;
            _lastCaptureStartedAt = DateTimeOffset.MinValue;
            RaiseStatus("抓拍已停止", _activeSessionDirectory);
            return true;
        }
    }

    public async Task CaptureOnceAsync(string reason)
    {
        var isTestCapture = reason == "test";
        var previousSessionDirectory = _activeSessionDirectory;
        if (isTestCapture)
        {
            _activeSessionDirectory = CreateSessionDirectory("test");
        }
        else if (_activeSessionDirectory is null)
        {
            return;
        }

        var sessionDirectory = _activeSessionDirectory;
        if (sessionDirectory is null)
        {
            return;
        }

        if (!await _captureLock.WaitAsync(0).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(sessionDirectory);
            var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var screenPath = Path.Combine(sessionDirectory, $"{stamp}_screen.jpg");
            var cameraPath = Path.Combine(sessionDirectory, $"{stamp}_camera.jpg");

            string? screenError = null;
            string? cameraError = null;

            try
            {
                CaptureScreen(screenPath);
            }
            catch (Exception ex)
            {
                screenError = ex.Message;
            }

            try
            {
                cameraError = await CaptureCameraAsync(cameraPath).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                cameraError = ex.Message;
            }

            Interlocked.Increment(ref _captureCount);
            File.AppendAllText(
                Path.Combine(sessionDirectory, "capture.log"),
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}\treason={reason}\tscreen={Path.GetFileName(screenPath)}\tcamera={Path.GetFileName(cameraPath)}\tscreen_error={screenError ?? ""}\tcamera_error={cameraError ?? ""}{Environment.NewLine}");

            CaptureCompleted?.Invoke(this, new CaptureCompletedEventArgs(
                sessionDirectory,
                screenError is null ? screenPath : null,
                cameraError is null && File.Exists(cameraPath) ? cameraPath : null,
                screenError,
                cameraError,
                _captureCount));
        }
        finally
        {
            if (isTestCapture)
            {
                _activeSessionDirectory = previousSessionDirectory;
            }

            _captureLock.Release();
        }
    }

    public async Task<IReadOnlyList<string>> ListCameraDevicesAsync()
    {
        var ffmpeg = ResolveFfmpegPath();
        if (ffmpeg is null)
        {
            return Array.Empty<string>();
        }

        var psi = CreateHiddenProcessStartInfo(ffmpeg);
        psi.ArgumentList.Add("-hide_banner");
        psi.ArgumentList.Add("-list_devices");
        psi.ArgumentList.Add("true");
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add("dshow");
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add("dummy");

        using var process = Process.Start(psi);
        if (process is null)
        {
            return Array.Empty<string>();
        }

        var errorTask = process.StandardError.ReadToEndAsync();
        var outputTask = process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync().ConfigureAwait(false);
        var text = await errorTask.ConfigureAwait(false) + await outputTask.ConfigureAwait(false);

        var devices = new List<string>();
        var inVideoSection = false;
        foreach (var line in text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None))
        {
            if (line.Contains("DirectShow video devices", StringComparison.OrdinalIgnoreCase))
            {
                inVideoSection = true;
                continue;
            }

            if (line.Contains("DirectShow audio devices", StringComparison.OrdinalIgnoreCase))
            {
                inVideoSection = false;
                continue;
            }

            if (!inVideoSection || line.Contains("Alternative name", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var match = Regex.Match(line, "\"(?<name>.+?)\"");
            if (!match.Success)
            {
                continue;
            }

            var name = match.Groups["name"].Value.Trim();
            if (!string.IsNullOrWhiteSpace(name) && !devices.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                devices.Add(name);
            }
        }

        return devices;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Stop();
        _captureLock.Dispose();
    }

    private string CreateSessionDirectory(string prefix = "triggered")
    {
        var root = string.IsNullOrWhiteSpace(_config.EvidenceRoot)
            ? AppConfig.CreateDefault().EvidenceRoot
            : _config.EvidenceRoot;
        var directory = Path.Combine(root, $"{DateTime.Now:yyyyMMdd_HHmmss}_{prefix}");
        Directory.CreateDirectory(directory);
        return directory;
    }

    private void AppendEventLog(DeviceInputEvent inputEvent, string action)
    {
        if (_activeSessionDirectory is null)
        {
            return;
        }

        File.AppendAllText(
            Path.Combine(_activeSessionDirectory, "event.log"),
            $"{inputEvent.Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz}\t{action}\t{inputEvent.KindLabel}\t{inputEvent.DispositionLabel}\t{inputEvent.DeviceName}{Environment.NewLine}");
    }

    private void CaptureScreen(string path)
    {
        var bounds = Rectangle.Empty;
        foreach (var screen in Screen.AllScreens)
        {
            bounds = bounds == Rectangle.Empty ? screen.Bounds : Rectangle.Union(bounds, screen.Bounds);
        }

        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            throw new InvalidOperationException("没有可截图的屏幕。");
        }

        using var bitmap = new Bitmap(bounds.Width, bounds.Height);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size);

        var scale = Math.Clamp(_config.ScreenScalePercent, 20, 100) / 100.0;
        var targetWidth = Math.Max(1, (int)Math.Round(bitmap.Width * scale));
        var targetHeight = Math.Max(1, (int)Math.Round(bitmap.Height * scale));
        using var scaled = new Bitmap(targetWidth, targetHeight);
        using (var scaledGraphics = Graphics.FromImage(scaled))
        {
            scaledGraphics.CompositingQuality = CompositingQuality.HighSpeed;
            scaledGraphics.InterpolationMode = InterpolationMode.Low;
            scaledGraphics.SmoothingMode = SmoothingMode.None;
            scaledGraphics.DrawImage(bitmap, 0, 0, targetWidth, targetHeight);
        }

        SaveJpeg(scaled, path, Math.Clamp(_config.ScreenJpegQuality, 20L, 85L));
    }

    private async Task<string?> CaptureCameraAsync(string cameraPath)
    {
        var ffmpeg = ResolveFfmpegPath();
        if (ffmpeg is null)
        {
            return "未找到 ffmpeg.exe，已仅保存屏幕截图。";
        }

        var camera = _config.CameraDeviceName;
        if (string.IsNullOrWhiteSpace(camera))
        {
            var devices = await ListCameraDevicesAsync().ConfigureAwait(false);
            camera = devices.FirstOrDefault();
            if (string.IsNullOrWhiteSpace(camera))
            {
                return "未找到摄像头设备，已仅保存屏幕截图。";
            }

            _config.CameraDeviceName = camera;
        }

        var psi = CreateHiddenProcessStartInfo(ffmpeg);
        psi.ArgumentList.Add("-hide_banner");
        psi.ArgumentList.Add("-loglevel");
        psi.ArgumentList.Add("error");
        psi.ArgumentList.Add("-y");
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add("dshow");
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add($"video={camera}");
        psi.ArgumentList.Add("-frames:v");
        psi.ArgumentList.Add("1");
        psi.ArgumentList.Add(cameraPath);

        using var process = Process.Start(psi);
        if (process is null)
        {
            return "无法启动 ffmpeg 摄像头抓拍。";
        }

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var errorTask = process.StandardError.ReadToEndAsync();
        var outputTask = process.StandardOutput.ReadToEndAsync();
        try
        {
            await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch
            {
            }

            return "摄像头抓拍超时。";
        }

        if (process.ExitCode != 0 || !File.Exists(cameraPath))
        {
            var error = await errorTask.ConfigureAwait(false);
            _ = await outputTask.ConfigureAwait(false);
            return string.IsNullOrWhiteSpace(error) ? "摄像头抓拍失败。" : error.Trim();
        }

        return null;
    }

    private string? ResolveFfmpegPath()
    {
        if (!string.IsNullOrWhiteSpace(_config.FfmpegPath) && File.Exists(_config.FfmpegPath))
        {
            return _config.FfmpegPath;
        }

        _config.FfmpegPath = ToolDiscovery.FindFfmpeg();
        return _config.FfmpegPath;
    }

    private static ProcessStartInfo CreateHiddenProcessStartInfo(string fileName)
    {
        return new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true,
            StandardErrorEncoding = Encoding.UTF8,
            StandardOutputEncoding = Encoding.UTF8
        };
    }

    private static void SaveJpeg(Bitmap bitmap, string path, long quality)
    {
        var encoder = ImageCodecInfo.GetImageEncoders()
            .FirstOrDefault(codec => codec.FormatID == ImageFormat.Jpeg.Guid);
        if (encoder is null)
        {
            bitmap.Save(path, ImageFormat.Jpeg);
            return;
        }

        using var parameters = new EncoderParameters(1);
        parameters.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
        bitmap.Save(path, encoder, parameters);
    }

    private void RaiseStatus(string text, string? folder)
    {
        StatusChanged?.Invoke(this, new CaptureStatusEventArgs(text, folder));
    }
}

internal sealed record CaptureStatusEventArgs(string StatusText, string? Folder);

internal sealed record CaptureCompletedEventArgs(
    string Folder,
    string? ScreenPath,
    string? CameraPath,
    string? ScreenError,
    string? CameraError,
    int CaptureCount);
