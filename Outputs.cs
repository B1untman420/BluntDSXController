using System.Runtime.InteropServices;
using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.DualShock4;
using Nefarius.ViGEm.Client.Targets.Xbox360;

namespace BluntDSX;

/// <summary>Owns the connection to the ViGEmBus driver, which is what makes virtual controllers exist.</summary>
public sealed class ViGEmHost : IDisposable
{
    ViGEmClient? _client;
    public bool Available => _client != null;
    public string Error { get; private set; } = "";

    public bool TryConnect()
    {
        if (_client != null) return true;
        try
        {
            _client = new ViGEmClient();
            Error = "";
            return true;
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            return false;
        }
    }

    public VirtualPad Create(VirtualPadType type) => new(_client!, type);

    public void Dispose()
    {
        _client?.Dispose();
        _client = null;
    }
}

/// <summary>One emulated Xbox 360 or DualShock 4 controller.</summary>
public sealed class VirtualPad : IDisposable
{
    public VirtualPadType Type { get; }
    readonly IXbox360Controller? _x;
    readonly IDualShock4Controller? _d;
    PadState _last;
    bool _sent;

    // Written by the driver's callback thread, read by the engine thread.
    public volatile byte RumbleLow, RumbleHigh;
    public volatile int GameLight = -1;   // 0xRRGGBB set by the game on a virtual DualShock 4, or -1

    public VirtualPad(ViGEmClient client, VirtualPadType type)
    {
        Type = type;
        try
        {
            if (type == VirtualPadType.Xbox360)
            {
                _x = client.CreateXbox360Controller();
                _x.AutoSubmitReport = false;
                _x.FeedbackReceived += (_, e) => { RumbleLow = e.LargeMotor; RumbleHigh = e.SmallMotor; };
                _x.Connect();
            }
            else
            {
                _d = client.CreateDualShock4Controller();
                _d.AutoSubmitReport = false;
#pragma warning disable CS0618 // the event is marked obsolete but is the simplest way to get rumble and lightbar
                _d.FeedbackReceived += (_, e) =>
                {
                    RumbleLow = e.LargeMotor;
                    RumbleHigh = e.SmallMotor;
                    GameLight = (e.LightbarColor.Red << 16) | (e.LightbarColor.Green << 8) | e.LightbarColor.Blue;
                };
#pragma warning restore CS0618
                _d.Connect();
            }
        }
        catch
        {
            Dispose();   // do not leave a half-connected controller behind
            throw;
        }
    }

    string? _description;

    public string Describe()
    {
        if (_x == null) return "DualShock 4 controller";
        if (_description != null) return _description;
        // The player slot is not known until Windows has finished plugging the controller in.
        try { return _description = $"Xbox 360 controller (player {_x.UserIndex + 1})"; }
        catch (Exception) { return "Xbox 360 controller"; }
    }

    static short Axis(float v) => (short)Math.Clamp((int)MathF.Round(v * 32767f), -32768, 32767);
    static byte Byte(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);
    static byte Ds4Axis(float v) => (byte)Math.Clamp((int)MathF.Round(128f + v * 127f), 0, 255);

    /// <summary>Sends a state that has already been remapped to the emulated controller's layout.</summary>
    public void Submit(in PadState s)
    {
        if (_sent && s.Buttons == _last.Buttons && s.LX == _last.LX && s.LY == _last.LY && s.RX == _last.RX
            && s.RY == _last.RY && s.LT == _last.LT && s.RT == _last.RT) return;
        _last = s;
        _sent = true;

        if (_x != null)
        {
            _x.SetButtonState(Xbox360Button.A, s.Down(PadInput.A));
            _x.SetButtonState(Xbox360Button.B, s.Down(PadInput.B));
            _x.SetButtonState(Xbox360Button.X, s.Down(PadInput.X));
            _x.SetButtonState(Xbox360Button.Y, s.Down(PadInput.Y));
            _x.SetButtonState(Xbox360Button.LeftShoulder, s.Down(PadInput.LB));
            _x.SetButtonState(Xbox360Button.RightShoulder, s.Down(PadInput.RB));
            _x.SetButtonState(Xbox360Button.Back, s.Down(PadInput.Back));
            _x.SetButtonState(Xbox360Button.Start, s.Down(PadInput.Start));
            _x.SetButtonState(Xbox360Button.Guide, s.Down(PadInput.Guide));
            _x.SetButtonState(Xbox360Button.LeftThumb, s.Down(PadInput.LS));
            _x.SetButtonState(Xbox360Button.RightThumb, s.Down(PadInput.RS));
            _x.SetButtonState(Xbox360Button.Up, s.Down(PadInput.DUp));
            _x.SetButtonState(Xbox360Button.Down, s.Down(PadInput.DDown));
            _x.SetButtonState(Xbox360Button.Left, s.Down(PadInput.DLeft));
            _x.SetButtonState(Xbox360Button.Right, s.Down(PadInput.DRight));
            _x.SetAxisValue(Xbox360Axis.LeftThumbX, Axis(s.LX));
            _x.SetAxisValue(Xbox360Axis.LeftThumbY, Axis(s.LY));
            _x.SetAxisValue(Xbox360Axis.RightThumbX, Axis(s.RX));
            _x.SetAxisValue(Xbox360Axis.RightThumbY, Axis(s.RY));
            _x.SetSliderValue(Xbox360Slider.LeftTrigger, Byte(s.LT));
            _x.SetSliderValue(Xbox360Slider.RightTrigger, Byte(s.RT));
            _x.SubmitReport();
        }
        else if (_d != null)
        {
            _d.SetButtonState(DualShock4Button.Cross, s.Down(PadInput.A));
            _d.SetButtonState(DualShock4Button.Circle, s.Down(PadInput.B));
            _d.SetButtonState(DualShock4Button.Square, s.Down(PadInput.X));
            _d.SetButtonState(DualShock4Button.Triangle, s.Down(PadInput.Y));
            _d.SetButtonState(DualShock4Button.ShoulderLeft, s.Down(PadInput.LB));
            _d.SetButtonState(DualShock4Button.ShoulderRight, s.Down(PadInput.RB));
            _d.SetButtonState(DualShock4Button.TriggerLeft, s.LT > 0.1f);
            _d.SetButtonState(DualShock4Button.TriggerRight, s.RT > 0.1f);
            _d.SetButtonState(DualShock4Button.Share, s.Down(PadInput.Back));
            _d.SetButtonState(DualShock4Button.Options, s.Down(PadInput.Start));
            _d.SetButtonState(DualShock4Button.ThumbLeft, s.Down(PadInput.LS));
            _d.SetButtonState(DualShock4Button.ThumbRight, s.Down(PadInput.RS));
            _d.SetButtonState(DualShock4SpecialButton.Ps, s.Down(PadInput.Guide));
            _d.SetButtonState(DualShock4SpecialButton.Touchpad, s.Down(PadInput.Touchpad));

            bool u = s.Down(PadInput.DUp), d = s.Down(PadInput.DDown), l = s.Down(PadInput.DLeft), r = s.Down(PadInput.DRight);
            _d.SetDPadDirection(
                u && r ? DualShock4DPadDirection.Northeast :
                u && l ? DualShock4DPadDirection.Northwest :
                d && r ? DualShock4DPadDirection.Southeast :
                d && l ? DualShock4DPadDirection.Southwest :
                u ? DualShock4DPadDirection.North :
                d ? DualShock4DPadDirection.South :
                l ? DualShock4DPadDirection.West :
                r ? DualShock4DPadDirection.East : DualShock4DPadDirection.None);

            _d.SetAxisValue(DualShock4Axis.LeftThumbX, Ds4Axis(s.LX));
            _d.SetAxisValue(DualShock4Axis.LeftThumbY, Ds4Axis(-s.LY));   // DualShock: up is 0
            _d.SetAxisValue(DualShock4Axis.RightThumbX, Ds4Axis(s.RX));
            _d.SetAxisValue(DualShock4Axis.RightThumbY, Ds4Axis(-s.RY));
            _d.SetSliderValue(DualShock4Slider.LeftTrigger, Byte(s.LT));
            _d.SetSliderValue(DualShock4Slider.RightTrigger, Byte(s.RT));
            _d.SubmitReport();
        }
    }

    public void Dispose()
    {
        try { _x?.Disconnect(); } catch (Exception) { }
        try { _d?.Disconnect(); } catch (Exception) { }
    }
}

/// <summary>Turns controller input into keyboard and mouse input, for games with no controller support.</summary>
public sealed class KbmOutput
{
    readonly Bind[] _active = new Bind[PadInputs.All.Length];   // what each input is currently holding
    readonly double[] _repeat = new double[PadInputs.All.Length];
    readonly Dictionary<Bind, int> _held = [];
    double _mx, _my, _scroll;

    public void Update(in PadState s, Profile p, double dt)
    {
        foreach (var input in PadInputs.All)
        {
            int i = (int)input;
            bool isLeftDir = input is >= PadInput.LSUp and <= PadInput.LSRight;
            bool isRightDir = input is >= PadInput.RSUp and <= PadInput.RSRight;
            bool analog = isLeftDir || isRightDir || input is PadInput.LT or PadInput.RT;

            Bind bind = p.BindFor(input);
            if ((isLeftDir && p.LeftStickMode != StickMode.Keys) || (isRightDir && p.RightStickMode != StickMode.Keys))
                bind = default;

            bool pressed = bind.Kind != BindKind.None && s.Value(input) >= (analog ? (float)p.PressThreshold : 0.5f);
            Bind active = _active[i];

            if (active.Kind != BindKind.None && (!pressed || active != bind))
            {
                Release(active);
                _active[i] = active = default;
            }
            if (pressed && active.Kind == BindKind.None)
            {
                Press(bind);
                _active[i] = bind;
                _repeat[i] = 0.3;
            }
            else if (pressed && bind.Kind is BindKind.WheelUp or BindKind.WheelDown)
            {
                // Holding a wheel bind keeps scrolling.
                _repeat[i] -= dt;
                if (_repeat[i] <= 0) { Wheel(bind.Kind == BindKind.WheelUp ? 120 : -120); _repeat[i] = 0.08; }
            }
        }

        Stick(p.LeftStickMode, s.LX, s.LY, p, dt);
        Stick(p.RightStickMode, s.RX, s.RY, p, dt);
    }

    void Stick(StickMode mode, float x, float y, Profile p, double dt)
    {
        if (mode == StickMode.Mouse)
        {
            double mag = Math.Min(1.0, Math.Sqrt(x * x + y * y));
            if (mag <= 0) return;
            double speed = p.MouseSpeed * Math.Pow(mag, p.MouseCurve) * dt;
            _mx += x / mag * speed;
            _my += -y / mag * speed;
            int dx = (int)_mx, dy = (int)_my;
            if (dx == 0 && dy == 0) return;
            _mx -= dx;
            _my -= dy;
            SendMouse(MOUSEEVENTF_MOVE, dx, dy, 0);
        }
        else if (mode == StickMode.Scroll)
        {
            _scroll += y * p.ScrollSpeed * dt;
            int notches = (int)_scroll;
            if (notches == 0) return;
            _scroll -= notches;
            Wheel(notches * 120);
        }
    }

    void Press(Bind b)
    {
        _held.TryGetValue(b, out int n);
        _held[b] = n + 1;
        if (n == 0) Send(b, true);
    }

    void Release(Bind b)
    {
        if (!_held.TryGetValue(b, out int n)) return;
        if (n <= 1) { _held.Remove(b); Send(b, false); }
        else _held[b] = n - 1;
    }

    /// <summary>Lets go of everything, so no key is left stuck down when output stops.</summary>
    public void ReleaseAll()
    {
        foreach (var b in _held.Keys) Send(b, false);
        _held.Clear();
        Array.Clear(_active);
        _mx = _my = _scroll = 0;
    }

    static void Send(Bind b, bool down)
    {
        switch (b.Kind)
        {
            case BindKind.Key: SendKey(b.Vk, down); break;
            case BindKind.MouseLeft: SendMouse(down ? MOUSEEVENTF_LEFTDOWN : MOUSEEVENTF_LEFTUP, 0, 0, 0); break;
            case BindKind.MouseRight: SendMouse(down ? MOUSEEVENTF_RIGHTDOWN : MOUSEEVENTF_RIGHTUP, 0, 0, 0); break;
            case BindKind.MouseMiddle: SendMouse(down ? MOUSEEVENTF_MIDDLEDOWN : MOUSEEVENTF_MIDDLEUP, 0, 0, 0); break;
            case BindKind.MouseX1: SendMouse(down ? MOUSEEVENTF_XDOWN : MOUSEEVENTF_XUP, 0, 0, 1); break;
            case BindKind.MouseX2: SendMouse(down ? MOUSEEVENTF_XDOWN : MOUSEEVENTF_XUP, 0, 0, 2); break;
            case BindKind.WheelUp: if (down) Wheel(120); break;
            case BindKind.WheelDown: if (down) Wheel(-120); break;
        }
    }

    static void Wheel(int delta) => SendMouse(MOUSEEVENTF_WHEEL, 0, 0, delta);

    // ---- Win32 SendInput ----
    const uint INPUT_MOUSE = 0, INPUT_KEYBOARD = 1;
    const uint KEYEVENTF_EXTENDEDKEY = 0x1, KEYEVENTF_KEYUP = 0x2, KEYEVENTF_SCANCODE = 0x8;
    const uint MOUSEEVENTF_MOVE = 0x1, MOUSEEVENTF_LEFTDOWN = 0x2, MOUSEEVENTF_LEFTUP = 0x4, MOUSEEVENTF_RIGHTDOWN = 0x8,
        MOUSEEVENTF_RIGHTUP = 0x10, MOUSEEVENTF_MIDDLEDOWN = 0x20, MOUSEEVENTF_MIDDLEUP = 0x40, MOUSEEVENTF_XDOWN = 0x80,
        MOUSEEVENTF_XUP = 0x100, MOUSEEVENTF_WHEEL = 0x800;

    [StructLayout(LayoutKind.Sequential)]
    struct MOUSEINPUT { public int dx, dy; public int mouseData; public uint dwFlags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Explicit)]
    struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct INPUT { public uint type; public InputUnion u; }

    [DllImport("user32.dll", SetLastError = true)]
    static extern uint SendInput(uint count, INPUT[] inputs, int size);

    [DllImport("user32.dll")]
    static extern uint MapVirtualKeyW(uint code, uint mapType);

    // Keys whose scan code needs the "extended" flag (arrows, navigation cluster, right-hand modifiers...).
    static readonly HashSet<int> Extended =
        [0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2C, 0x2D, 0x2E, 0x5B, 0x5C, 0x5D, 0x6F, 0x90, 0xA3, 0xA5];

    static void SendKey(int vk, bool down)
    {
        // Scan codes rather than virtual keys: many games read the keyboard at that level.
        uint scan = MapVirtualKeyW((uint)vk, 0);
        var input = new INPUT { type = INPUT_KEYBOARD };
        if (scan != 0)
        {
            input.u.ki.wScan = (ushort)scan;
            input.u.ki.dwFlags = KEYEVENTF_SCANCODE | (Extended.Contains(vk) ? KEYEVENTF_EXTENDEDKEY : 0);
        }
        else
        {
            input.u.ki.wVk = (ushort)vk;   // media keys and the like have no scan code
        }
        if (!down) input.u.ki.dwFlags |= KEYEVENTF_KEYUP;
        SendInput(1, [input], Marshal.SizeOf<INPUT>());
    }

    static void SendMouse(uint flags, int dx, int dy, int data)
    {
        var input = new INPUT { type = INPUT_MOUSE };
        input.u.mi.dx = dx;
        input.u.mi.dy = dy;
        input.u.mi.mouseData = data;
        input.u.mi.dwFlags = flags;
        SendInput(1, [input], Marshal.SizeOf<INPUT>());
    }
}
