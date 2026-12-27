namespace NeonMon.Models;

internal enum WidgetSize
{
    Small,
    Medium,
    Large,
    // Only pulses that list it in SizeChoices use it; the Notes pulse sizes it by dragging.
    Custom
}

internal enum DockEdge
{
    Top,
    Bottom,
    Left,
    Right
}

internal enum RevealState
{
    Hidden,
    Peek,
    Open
}

internal enum QuotaDisplay
{
    Remaining,
    Used
}

internal enum FullscreenBehavior
{
    StayOnTop,
    Hide
}

internal enum HiddenTabStyle
{
    TwoLines,
    OneLine,
    // Only changes the tab from three rows; one and two look like TwoLines.
    Beads
}

internal enum MuteLength
{
    Hour,
    Tomorrow,
    UntilOff
}

internal enum MinMaxGoal
{
    MaxOut,
    Off
}

internal enum LowQuotaColors
{
    Warn,
    Reward
}

internal enum MenuStyle
{
    Windows,
    Dark
}

internal enum TooltipSize
{
    Small,
    Medium,
    Large
}

internal enum NoteTextSize
{
    Small,
    Medium,
    Large
}

// Values match the RegisterHotKey MOD_ flags.
[Flags]
internal enum HotkeyModifiers
{
    None = 0,
    Alt = 1,
    Control = 2,
    Shift = 4,
    Win = 8
}

internal enum HiddenMetric
{
    Cpu,
    Gpu,
    Memory,
    Drive
}

// Names match the embedded Assets/Sounds/<name>.wav files.
internal enum SoundCue
{
    Hover,
    Click,
    Peek,
    Unpeek,
    Open,
    Hide,
    Success,
    Failure
}

[Flags]
internal enum PeekValues
{
    None = 0,
    Cpu = 1,
    CpuTemperature = 2,
    Gpu = 4,
    GpuTemperature = 8,
    Memory = 16,
    Uptime = 32
}
