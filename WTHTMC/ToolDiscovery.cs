namespace WTHTMC;

internal static class ToolDiscovery
{
    public static string? FindFfmpeg()
    {
        var candidates = new List<string>();
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var entry in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            candidates.Add(Path.Combine(entry.Trim(), "ffmpeg.exe"));
        }

        candidates.AddRange(new[]
        {
            @"E:\ffmpeg\bin\ffmpeg.exe",
            @"D:\ffmpeg\bin\ffmpeg.exe",
            @"C:\ffmpeg\bin\ffmpeg.exe",
            Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe"),
            Path.Combine(AppContext.BaseDirectory, "tools", "ffmpeg.exe")
        });

        return candidates.FirstOrDefault(File.Exists);
    }
}
