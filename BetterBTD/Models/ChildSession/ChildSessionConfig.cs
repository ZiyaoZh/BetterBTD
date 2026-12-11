namespace BetterBTD.Models.ChildSession;

public sealed class ChildSessionConfig
{
    public ChildSessionWindowPosition? NormalWindowPosition { get; set; }

    public ChildSessionWindowPosition? SmallWindowPosition { get; set; }

    public bool TopmostEnabled { get; set; }

    public bool SmartSizingEnabled { get; set; } = true;

    public bool KeepAspectRatio { get; set; } = true;

    public bool SendSystemShortcutsToRemote { get; set; } = true;

    public bool AudioMuted { get; set; }

    public bool WatchModeEnabled { get; set; }

    public ChildSessionConfig Clone()
    {
        return new ChildSessionConfig
        {
            NormalWindowPosition = NormalWindowPosition is null
                ? null
                : new ChildSessionWindowPosition(NormalWindowPosition.Left, NormalWindowPosition.Top),
            SmallWindowPosition = SmallWindowPosition is null
                ? null
                : new ChildSessionWindowPosition(SmallWindowPosition.Left, SmallWindowPosition.Top),
            TopmostEnabled = TopmostEnabled,
            SmartSizingEnabled = SmartSizingEnabled,
            KeepAspectRatio = KeepAspectRatio,
            SendSystemShortcutsToRemote = SendSystemShortcutsToRemote,
            AudioMuted = AudioMuted,
            WatchModeEnabled = WatchModeEnabled,
        };
    }
}

public sealed class ChildSessionWindowPosition
{
    public ChildSessionWindowPosition()
    {
    }

    public ChildSessionWindowPosition(int left, int top)
    {
        Left = left;
        Top = top;
    }

    public int Left { get; set; }

    public int Top { get; set; }
}
