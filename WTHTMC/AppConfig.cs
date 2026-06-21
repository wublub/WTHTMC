using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WTHTMC;

internal sealed class ConfigStore : IDisposable
{
    private readonly string _directory;
    private readonly string _legacyConfigPath;
    public string ConfigPath { get; }
    public string RuntimeStatePath { get; }

    public ConfigStore()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        _directory = Path.Combine(
            appData,
            AppIdentity.Name);
        ConfigPath = Path.Combine(_directory, "config.json");
        RuntimeStatePath = Path.Combine(_directory, "runtime_state.json");
        _legacyConfigPath = Path.Combine(appData, AppIdentity.LegacyName, "config.json");
    }

    public AppConfig Load()
    {
        Directory.CreateDirectory(_directory);
        var pathToLoad = ConfigPath;
        if (!File.Exists(pathToLoad) && File.Exists(_legacyConfigPath))
        {
            pathToLoad = _legacyConfigPath;
        }

        if (!File.Exists(pathToLoad))
        {
            return AppConfig.CreateDefault();
        }

        try
        {
            var json = File.ReadAllText(pathToLoad);
            var config = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions()) ?? AppConfig.CreateDefault();
            if (!pathToLoad.Equals(ConfigPath, StringComparison.OrdinalIgnoreCase))
            {
                Save(config);
            }

            return config;
        }
        catch
        {
            return AppConfig.CreateDefault();
        }
    }

    public void Save(AppConfig config)
    {
        Directory.CreateDirectory(_directory);
        var json = JsonSerializer.Serialize(config, JsonOptions());
        File.WriteAllText(ConfigPath, json);
    }

    public void Dispose()
    {
    }

    private static JsonSerializerOptions JsonOptions() => new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
}

internal sealed class AppConfig
{
    public string EvidenceRoot { get; set; } = "";
    public int CaptureIntervalSeconds { get; set; } = 5;
    public string? FfmpegPath { get; set; }
    public string? CameraDeviceName { get; set; }
    public HashSet<string> IgnoredDeviceKeys { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> AllowedDeviceKeys { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public bool RemoteWhitelistMode { get; set; } = true;
    public bool TrustedOnlyMode { get; set; } = true;
    public bool HideToTrayWhenMonitoring { get; set; } = true;
    public bool StartWithWindows { get; set; }
    public bool UseMonitoringSchedule { get; set; }
    public string ScheduleStartTime { get; set; } = "22:00";
    public string ScheduleEndTime { get; set; } = "07:00";
    public int ScreenScalePercent { get; set; } = 50;
    public long ScreenJpegQuality { get; set; } = 45;
    public string? PasswordSaltBase64 { get; set; }
    public string? PasswordHashBase64 { get; set; }
    public int PasswordIterations { get; set; } = 150_000;

    [JsonIgnore]
    public bool HasPassword => !string.IsNullOrWhiteSpace(PasswordSaltBase64) &&
                               !string.IsNullOrWhiteSpace(PasswordHashBase64);

    public static AppConfig CreateDefault()
    {
        var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        if (string.IsNullOrWhiteSpace(pictures))
        {
            pictures = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }

        return new AppConfig
        {
            EvidenceRoot = Path.Combine(pictures, AppIdentity.Name),
            CaptureIntervalSeconds = 5,
            FfmpegPath = ToolDiscovery.FindFfmpeg()
        };
    }

    public void SetPassword(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = HashPassword(password, salt, PasswordIterations);
        PasswordSaltBase64 = Convert.ToBase64String(salt);
        PasswordHashBase64 = Convert.ToBase64String(hash);
    }

    public bool VerifyPassword(string password)
    {
        if (!HasPassword)
        {
            return false;
        }

        try
        {
            var salt = Convert.FromBase64String(PasswordSaltBase64!);
            var expected = Convert.FromBase64String(PasswordHashBase64!);
            var actual = HashPassword(password, salt, PasswordIterations);
            return CryptographicOperations.FixedTimeEquals(expected, actual);
        }
        catch
        {
            return false;
        }
    }

    public string NormalizeDeviceKey(string? deviceName)
    {
        return (deviceName ?? RawInputMonitor.UnknownDeviceName).Trim().ToUpperInvariant();
    }

    public bool IsIgnoredDevice(string? deviceName)
    {
        return IgnoredDeviceKeys.Contains(NormalizeDeviceKey(deviceName));
    }

    public bool ShouldIgnoreInput(string? deviceName, bool looksRemote)
    {
        var key = NormalizeDeviceKey(deviceName);
        if (RawInputMonitor.IsKnownUuRemoteDevice(deviceName))
        {
            return true;
        }

        if (IgnoredDeviceKeys.Contains(key))
        {
            return true;
        }

        if (RemoteWhitelistMode)
        {
            return false;
        }

        if (TrustedOnlyMode)
        {
            return !AllowedDeviceKeys.Contains(key);
        }

        if (AllowedDeviceKeys.Contains(key))
        {
            return false;
        }

        return looksRemote;
    }

    public bool SanitizeDeviceRules()
    {
        var changed = false;
        IgnoredDeviceKeys = new HashSet<string>(
            IgnoredDeviceKeys.Select(NormalizeDeviceKey),
            StringComparer.OrdinalIgnoreCase);
        AllowedDeviceKeys = new HashSet<string>(
            AllowedDeviceKeys.Select(NormalizeDeviceKey),
            StringComparer.OrdinalIgnoreCase);

        foreach (var key in AllowedDeviceKeys.ToArray())
        {
            if (!RawInputMonitor.IsKnownUuRemoteDevice(key))
            {
                continue;
            }

            AllowedDeviceKeys.Remove(key);
            IgnoredDeviceKeys.Add(key);
            changed = true;
        }

        if (!RemoteWhitelistMode)
        {
            var unknownKey = NormalizeDeviceKey(RawInputMonitor.UnknownDeviceName);
            if (IgnoredDeviceKeys.Add(unknownKey))
            {
                changed = true;
            }
        }
        else
        {
            var unknownKey = NormalizeDeviceKey(RawInputMonitor.UnknownDeviceName);
            if (IgnoredDeviceKeys.Remove(unknownKey))
            {
                changed = true;
            }
        }

        return changed;
    }

    private static byte[] HashPassword(string password, byte[] salt, int iterations)
    {
        return Rfc2898DeriveBytes.Pbkdf2(
            password,
            salt,
            iterations,
            HashAlgorithmName.SHA256,
            32);
    }
}
