namespace BluntDSX;

/// <summary>Every input a physical controller can produce, in one list. The first block are the
/// controls a virtual controller also has; the stick directions exist so sticks can be bound to keys.</summary>
public enum PadInput
{
    A, B, X, Y, LB, RB, LT, RT, Back, Start, Guide, LS, RS, DUp, DDown, DLeft, DRight,
    Touchpad, Paddle1, Paddle2, Paddle3, Paddle4,
    LSUp, LSDown, LSLeft, LSRight, RSUp, RSDown, RSLeft, RSRight,
}

public static class PadInputs
{
    /// <summary>Controls that exist on the emulated controller (valid remap targets).</summary>
    public static readonly PadInput[] Targets =
    [
        PadInput.A, PadInput.B, PadInput.X, PadInput.Y, PadInput.LB, PadInput.RB, PadInput.LT, PadInput.RT,
        PadInput.Back, PadInput.Start, PadInput.Guide, PadInput.LS, PadInput.RS,
        PadInput.DUp, PadInput.DDown, PadInput.DLeft, PadInput.DRight, PadInput.Touchpad,
    ];

    /// <summary>Physical buttons and triggers (valid remap sources).</summary>
    public static readonly PadInput[] Buttons =
    [
        .. Targets, PadInput.Paddle1, PadInput.Paddle2, PadInput.Paddle3, PadInput.Paddle4,
    ];

    public static readonly PadInput[] All = Enum.GetValues<PadInput>();

    public static string Label(PadInput i) => i switch
    {
        PadInput.A => "A  /  Cross",
        PadInput.B => "B  /  Circle",
        PadInput.X => "X  /  Square",
        PadInput.Y => "Y  /  Triangle",
        PadInput.LB => "LB  /  L1",
        PadInput.RB => "RB  /  R1",
        PadInput.LT => "LT  /  L2",
        PadInput.RT => "RT  /  R2",
        PadInput.Back => "Back  /  Share",
        PadInput.Start => "Start  /  Options",
        PadInput.Guide => "Guide  /  PS",
        PadInput.LS => "Left stick click",
        PadInput.RS => "Right stick click",
        PadInput.DUp => "D-pad up",
        PadInput.DDown => "D-pad down",
        PadInput.DLeft => "D-pad left",
        PadInput.DRight => "D-pad right",
        PadInput.Touchpad => "Touchpad / Share / Capture",
        PadInput.Paddle1 => "Paddle 1 (upper right)",
        PadInput.Paddle2 => "Paddle 2 (upper left)",
        PadInput.Paddle3 => "Paddle 3 (lower right)",
        PadInput.Paddle4 => "Paddle 4 (lower left)",
        PadInput.LSUp => "Left stick up",
        PadInput.LSDown => "Left stick down",
        PadInput.LSLeft => "Left stick left",
        PadInput.LSRight => "Left stick right",
        PadInput.RSUp => "Right stick up",
        PadInput.RSDown => "Right stick down",
        PadInput.RSLeft => "Right stick left",
        PadInput.RSRight => "Right stick right",
        _ => i.ToString(),
    };

    public static string ShortLabel(PadInput i) => i switch
    {
        PadInput.DUp => "↑", PadInput.DDown => "↓", PadInput.DLeft => "←", PadInput.DRight => "→",
        PadInput.Touchpad => "Pad", PadInput.Paddle1 => "P1", PadInput.Paddle2 => "P2",
        PadInput.Paddle3 => "P3", PadInput.Paddle4 => "P4",
        _ => i.ToString(),
    };
}

/// <summary>One controller's state. Sticks are -1..1 with up and right positive; triggers are 0..1.</summary>
public struct PadState
{
    public uint Buttons;          // bit n = (PadInput)n, digital buttons only
    public float LX, LY, RX, RY;
    public float LT, RT;

    public readonly bool Down(PadInput b) => (Buttons & (1u << (int)b)) != 0;
    public void Set(PadInput b, bool down)
    {
        if (down) Buttons |= 1u << (int)b; else Buttons &= ~(1u << (int)b);
    }

    /// <summary>How far a control is pressed, 0..1. Works for buttons, triggers and stick directions.</summary>
    public readonly float Value(PadInput i) => i switch
    {
        PadInput.LT => LT,
        PadInput.RT => RT,
        PadInput.LSUp => Math.Max(0, LY),
        PadInput.LSDown => Math.Max(0, -LY),
        PadInput.LSLeft => Math.Max(0, -LX),
        PadInput.LSRight => Math.Max(0, LX),
        PadInput.RSUp => Math.Max(0, RY),
        PadInput.RSDown => Math.Max(0, -RY),
        PadInput.RSLeft => Math.Max(0, -RX),
        PadInput.RSRight => Math.Max(0, RX),
        _ => Down(i) ? 1f : 0f,
    };
}
