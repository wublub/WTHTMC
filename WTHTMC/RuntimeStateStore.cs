using System.Text.Json;
using System.Text.Json.Serialization;

namespace WTHTMC;

internal sealed class RuntimeStateStore
{
    private readonly string _path;

    public RuntimeStateStore(string path)
    {
        _path = path;
    }

    public RuntimeState Load()
    {
        try
        {
            if (!File.Exists(_path))
            {
                return new RuntimeState();
            }

            var json = File.ReadAllText(_path);
            return JsonSerializer.Deserialize<RuntimeState>(json, JsonOptions()) ?? new RuntimeState();
        }
        catch
        {
            return new RuntimeState();
        }
    }

    public void MarkMonitoringStarted(string reason)
    {
        var now = DateTimeOffset.Now;
        Save(new RuntimeState
        {
            MonitoringActive = true,
            LastStartReason = reason,
            LastStartedAt = now,
            LastHeartbeatAt = now
        });
    }

    public void MarkHeartbeat()
    {
        var state = Load();
        if (!state.MonitoringActive)
        {
            return;
        }

        state.LastHeartbeatAt = DateTimeOffset.Now;
        Save(state);
    }

    public void MarkMonitoringStopped(string reason)
    {
        var state = Load();
        state.MonitoringActive = false;
        state.LastStopReason = reason;
        state.LastStoppedAt = DateTimeOffset.Now;
        Save(state);
    }

    public void MarkUnexpectedExitHandled()
    {
        var state = Load();
        state.MonitoringActive = false;
        state.UnexpectedExitHandledAt = DateTimeOffset.Now;
        Save(state);
    }

    private void Save(RuntimeState state)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var json = JsonSerializer.Serialize(state, JsonOptions());
        File.WriteAllText(_path, json);
    }

    private static JsonSerializerOptions JsonOptions() => new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
}

internal sealed class RuntimeState
{
    public bool MonitoringActive { get; set; }
    public string? LastStartReason { get; set; }
    public string? LastStopReason { get; set; }
    public DateTimeOffset? LastStartedAt { get; set; }
    public DateTimeOffset? LastHeartbeatAt { get; set; }
    public DateTimeOffset? LastStoppedAt { get; set; }
    public DateTimeOffset? UnexpectedExitHandledAt { get; set; }
}
