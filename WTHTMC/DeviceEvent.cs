namespace WTHTMC;

internal enum DeviceInputKind
{
    Mouse,
    Keyboard,
    Other
}

internal sealed record DeviceInputEvent(
    DateTimeOffset Timestamp,
    DeviceInputKind Kind,
    string DeviceName,
    bool LooksRemote,
    bool IsIgnored)
{
    public string DeviceKey => DeviceName.Trim().ToUpperInvariant();

    public string KindLabel => Kind switch
    {
        DeviceInputKind.Mouse => "鼠标",
        DeviceInputKind.Keyboard => "键盘",
        _ => "其他"
    };

    public string DispositionLabel
    {
        get
        {
            if (IsIgnored)
            {
                return "已忽略";
            }

            return LooksRemote ? "远程忽略" : "会触发";
        }
    }
}
