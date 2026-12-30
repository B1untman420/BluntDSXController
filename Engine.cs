using System.Diagnostics;
using System.Runtime.InteropServices;

namespace BluntDSX;

/// <summary>What the UI shows for one connected controller.</summary>
public sealed record DeviceView(uint Id, string Name, string Kind, int Battery, string Output, PadState State);

/// <summary>Reads every connected controller on its own thread and feeds the virtual controller
/// and keyboard/mouse outputs.</summary>
public sealed unsafe class Engine : IDisposable
{
    sealed class Device
    {
        public uint Id;
        public IntPtr Pad, Joy;      // exactly one is set
        public string Name = "";
        public int Type;
        public int Axes, Buttons, Hats;
        public int Battery = -1;
        public PadState Raw;
        public VirtualPad? Virtual;
        public double VirtualRetryAt;
        public bool FeedbackDirty = true;
        public ushort RumbleLow, RumbleHigh;
        public double RumbleRefresh;
        public int Light = -1;
    }

    readonly Thread _thread;
    readonly ViGEmHost _vigem = new();
    readonly KbmOutput _kbm = new();
    readonly List<Device> _devices = [];
    readonly HashSet<uint> _ignored = [];
    // Virtual controllers we created and have not yet seen appear as devices (type, give-up time).
    readonly List<(VirtualPadType Type, double Until)> _expected = [];
    int _driverRetry;
    double _now, _nextFocusCheck;
    bool _ownWindowFocused;
    volatile bool _quit;
    volatile bool _running;
    volatile Profile _profile = new();
    volatile bool _profileChanged = true;
    volatile DeviceView[] _views = [];
    volatile string _status = "Starting…";

    public DeviceView[] Devices => _views;
    public string Status => _status;
    public bool ViGEmAvailable { get; private set; }
    /// <summary>True once the first look for the driver has finished, so "missing" can be trusted.</summary>
    public bool ViGEmChecked { get; private set; }
    public string ViGEmError { get; private set; } = "";

    public bool Running
    {
        get => _running;
        set { _running = value; _profileChanged = true; }
    }

    public Engine()
    {
        _thread = new Thread(Loop) { IsBackground = true, Name = "BluntDSX engine" };
    }

    public void Start() => _thread.Start();

    /// <summary>Hands the engine its own copy of the profile, so UI edits never race the engine thread.</summary>
    public void SetProfile(Profile p)
    {
        _profile = p.Clone();
        _profileChanged = true;
    }

    public void Dispose()
    {
        _quit = true;
        if (_thread.IsAlive) _thread.Join(2000);
    }

    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
    [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    void Loop()
    {
        try
        {
            Run();
        }
        catch (Exception ex)
        {
            // Without this an engine fault would take the whole app down with keys possibly held.
            _status = "Controller engine stopped: " + ex.Message;
            App.Log(ex);
        }
    }

    void Run()
    {
        // No SDL window exists, so input has to be allowed while "in the background".
        Sdl.SetHint("SDL_JOYSTICK_ALLOW_BACKGROUND_EVENTS", "1");
        Sdl.SetHint("SDL_JOYSTICK_THREAD", "1");
        Sdl.SetHint("SDL_JOYSTICK_ENHANCED_REPORTS", "1");   // DualSense/DualShock rumble, lightbar, triggers
        if (!Sdl.Init(Sdl.INIT_GAMEPAD | Sdl.INIT_JOYSTICK | Sdl.INIT_EVENTS))
        {
            _status = "Controller input failed to start: " + Sdl.GetError();
            return;
        }

        ViGEmAvailable = _vigem.TryConnect();
        ViGEmError = _vigem.Error;
        ViGEmChecked = true;

        timeBeginPeriod(1);
        var clock = Stopwatch.StartNew();
        double last = 0, nextScan = 0, nextView = 0;
        bool wasRunning = false;

        try
        {
            while (!_quit)
            {
                double now = clock.Elapsed.TotalSeconds;
                double dt = Math.Min(0.05, now - last);
                last = now;
                _now = now;

                if (now >= _nextFocusCheck)
                {
                    _nextFocusCheck = now + 0.1;
                    GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
                    _ownWindowFocused = pid == (uint)Environment.ProcessId;
                }

                Sdl.PumpEvents();
                Sdl.FlushEvents(0, 0xFFFF);   // state is polled, so the queue is just discarded

                if (now >= nextScan)
                {
                    nextScan = now + 0.5;
                    Scan();
                }

                Profile p = _profile;
                bool running = _running;
                if (_profileChanged)
                {
                    _profileChanged = false;
                    _kbm.ReleaseAll();
                    foreach (var d in _devices) d.FeedbackDirty = true;
                }

                PadState merged = default;
                foreach (var d in _devices)
                {
                    d.Raw = Read(d);
                    PadState s = Condition(d.Raw, p);
                    Merge(ref merged, s);
                    UpdateVirtual(d, s, p, running);
                    UpdateFeedback(d, p, running, dt);
                }

                // Never type into our own window: a controller button bound to Space or Enter would
                // otherwise press whatever control has focus, including the Stop button.
                bool kbm = running && p.KbmEnabled && !_ownWindowFocused;
                if (kbm) _kbm.Update(merged, p, dt);
                else if (wasRunning) _kbm.ReleaseAll();
                wasRunning = kbm;

                if (now >= nextView)
                {
                    nextView = now + 1.0 / 60;
                    Publish(p, running);
                }

                Thread.Sleep(3);
            }
        }
        finally
        {
            _kbm.ReleaseAll();
            foreach (var d in _devices) Close(d);
            _devices.Clear();
            _vigem.Dispose();
            timeEndPeriod(1);
            Sdl.Quit();
        }
    }

    // ---- device discovery ----

    void Scan()
    {
        // Pick the driver up without a restart if it gets installed while the app is open.
        if (!_vigem.Available && ++_driverRetry % 6 == 0)
        {
            ViGEmAvailable = _vigem.TryConnect();
            ViGEmError = _vigem.Error;
        }

        uint[] ids = Sdl.GetJoysticks();

        for (int i = _devices.Count - 1; i >= 0; i--)
        {
            if (Array.IndexOf(ids, _devices[i].Id) >= 0) continue;
            Close(_devices[i]);
            _devices.RemoveAt(i);
        }
        _ignored.RemoveWhere(id => Array.IndexOf(ids, id) < 0);

        foreach (uint id in ids)
        {
            if (_ignored.Contains(id) || _devices.Exists(d => d.Id == id)) continue;

            // Our own emulated controllers show up as new devices; reading them back would loop forever.
            // The driver's place in the device tree is the reliable test. As a second line of defence,
            // a device with a virtual controller's hardware ID that appears right after we created one
            // is assumed to be ours.
            ushort vid = Sdl.GetJoystickVendorForID(id), pid = Sdl.GetJoystickProductForID(id);
            VirtualPadType looksLike = (vid, pid) switch
            {
                (0x045E, 0x028E) => VirtualPadType.Xbox360,
                (0x054C, 0x05C4) => VirtualPadType.DualShock4,
                _ => VirtualPadType.None,
            };
            _expected.RemoveAll(x => x.Until < _now);
            int expected = looksLike == VirtualPadType.None ? -1 : _expected.FindIndex(x => x.Type == looksLike);
            if (DeviceTree.IsVirtual(Sdl.GetJoystickPathForID(id)) || expected >= 0)
            {
                if (expected >= 0) _expected.RemoveAt(expected);
                _ignored.Add(id);
                continue;
            }

            var dev = new Device { Id = id, Name = Sdl.GetJoystickNameForID(id) };
            if (Sdl.IsGamepad(id))
            {
                dev.Pad = Sdl.OpenGamepad(id);
                if (dev.Pad == IntPtr.Zero) { _ignored.Add(id); continue; }
                dev.Type = Sdl.GetGamepadType(dev.Pad);
            }
            else
            {
                dev.Joy = Sdl.OpenJoystick(id);
                if (dev.Joy == IntPtr.Zero) { _ignored.Add(id); continue; }
                dev.Axes = Sdl.GetNumJoystickAxes(dev.Joy);
                dev.Buttons = Sdl.GetNumJoystickButtons(dev.Joy);
                dev.Hats = Sdl.GetNumJoystickHats(dev.Joy);
            }
            if (string.IsNullOrWhiteSpace(dev.Name)) dev.Name = "Controller";
            _devices.Add(dev);
        }

        foreach (var d in _devices)
        {
            if (d.Pad == IntPtr.Zero) continue;
            int state = Sdl.GetGamepadPowerInfo(d.Pad, out int pct);
            d.Battery = state is 1 or 3 or 4 ? pct : -1;
        }
    }

    static void Close(Device d)
    {
        d.Virtual?.Dispose();
        d.Virtual = null;
        if (d.Pad != IntPtr.Zero)
        {
            Sdl.RumbleGamepad(d.Pad, 0, 0, 0);
            if (d.Type == 6) DualSense.SendTriggers(d.Pad, TriggerEffect.Off, TriggerEffect.Off);
            Sdl.CloseGamepad(d.Pad);
        }
        if (d.Joy != IntPtr.Zero) Sdl.CloseJoystick(d.Joy);
        d.Pad = d.Joy = IntPtr.Zero;
    }

    // ---- reading ----

    static float Stick(short v) => Math.Clamp(v / 32767f, -1f, 1f);

    static PadState Read(Device d)
    {
        var s = new PadState();
        if (d.Pad != IntPtr.Zero)
        {
            IntPtr p = d.Pad;
            s.Set(PadInput.A, Sdl.GetGamepadButton(p, Sdl.BtnSouth));
            s.Set(PadInput.B, Sdl.GetGamepadButton(p, Sdl.BtnEast));
            s.Set(PadInput.X, Sdl.GetGamepadButton(p, Sdl.BtnWest));
            s.Set(PadInput.Y, Sdl.GetGamepadButton(p, Sdl.BtnNorth));
            s.Set(PadInput.LB, Sdl.GetGamepadButton(p, Sdl.BtnLeftShoulder));
            s.Set(PadInput.RB, Sdl.GetGamepadButton(p, Sdl.BtnRightShoulder));
            s.Set(PadInput.Back, Sdl.GetGamepadButton(p, Sdl.BtnBack));
            s.Set(PadInput.Start, Sdl.GetGamepadButton(p, Sdl.BtnStart));
            s.Set(PadInput.Guide, Sdl.GetGamepadButton(p, Sdl.BtnGuide));
            s.Set(PadInput.LS, Sdl.GetGamepadButton(p, Sdl.BtnLeftStick));
            s.Set(PadInput.RS, Sdl.GetGamepadButton(p, Sdl.BtnRightStick));
            s.Set(PadInput.DUp, Sdl.GetGamepadButton(p, Sdl.BtnDUp));
            s.Set(PadInput.DDown, Sdl.GetGamepadButton(p, Sdl.BtnDDown));
            s.Set(PadInput.DLeft, Sdl.GetGamepadButton(p, Sdl.BtnDLeft));
            s.Set(PadInput.DRight, Sdl.GetGamepadButton(p, Sdl.BtnDRight));
            s.Set(PadInput.Touchpad, Sdl.GetGamepadButton(p, Sdl.BtnTouchpad) || Sdl.GetGamepadButton(p, Sdl.BtnMisc1));
            s.Set(PadInput.Paddle1, Sdl.GetGamepadButton(p, Sdl.BtnRightPaddle1));
            s.Set(PadInput.Paddle2, Sdl.GetGamepadButton(p, Sdl.BtnLeftPaddle1));
            s.Set(PadInput.Paddle3, Sdl.GetGamepadButton(p, Sdl.BtnRightPaddle2));
            s.Set(PadInput.Paddle4, Sdl.GetGamepadButton(p, Sdl.BtnLeftPaddle2));
            s.LX = Stick(Sdl.GetGamepadAxis(p, Sdl.AxLeftX));
            s.LY = -Stick(Sdl.GetGamepadAxis(p, Sdl.AxLeftY));
            s.RX = Stick(Sdl.GetGamepadAxis(p, Sdl.AxRightX));
            s.RY = -Stick(Sdl.GetGamepadAxis(p, Sdl.AxRightY));
            s.LT = Math.Clamp(Sdl.GetGamepadAxis(p, Sdl.AxLeftTrigger) / 32767f, 0f, 1f);
            s.RT = Math.Clamp(Sdl.GetGamepadAxis(p, Sdl.AxRightTrigger) / 32767f, 0f, 1f);
        }
        else if (d.Joy != IntPtr.Zero)
        {
            // A device SDL has no layout for (wheel, flight stick, obscure pad): use the most common
            // generic ordering and let the user remap from there.
            IntPtr j = d.Joy;
            ReadOnlySpan<PadInput> order =
            [
                PadInput.A, PadInput.B, PadInput.X, PadInput.Y, PadInput.LB, PadInput.RB, PadInput.LT, PadInput.RT,
                PadInput.Back, PadInput.Start, PadInput.LS, PadInput.RS, PadInput.Guide, PadInput.Touchpad,
            ];
            for (int b = 0; b < Math.Min(d.Buttons, order.Length); b++)
            {
                bool down = Sdl.GetJoystickButton(j, b);
                if (order[b] == PadInput.LT) s.LT = down ? 1 : 0;
                else if (order[b] == PadInput.RT) s.RT = down ? 1 : 0;
                else s.Set(order[b], down);
            }
            if (d.Axes > 0) s.LX = Stick(Sdl.GetJoystickAxis(j, 0));
            if (d.Axes > 1) s.LY = -Stick(Sdl.GetJoystickAxis(j, 1));
            if (d.Axes > 2) s.RX = Stick(Sdl.GetJoystickAxis(j, 2));
            if (d.Axes > 3) s.RY = -Stick(Sdl.GetJoystickAxis(j, 3));
            if (d.Hats > 0)
            {
                byte hat = Sdl.GetJoystickHat(j, 0);
                s.Set(PadInput.DUp, (hat & 1) != 0);
                s.Set(PadInput.DRight, (hat & 2) != 0);
                s.Set(PadInput.DDown, (hat & 4) != 0);
                s.Set(PadInput.DLeft, (hat & 8) != 0);
            }
        }
        return s;
    }

    /// <summary>Applies deadzones and axis inversion.</summary>
    static PadState Condition(PadState s, Profile p)
    {
        Deadzone(ref s.LX, ref s.LY, (float)p.LeftDeadzone);
        Deadzone(ref s.RX, ref s.RY, (float)p.RightDeadzone);
        s.LT = Trigger(s.LT, (float)p.TriggerDeadzone);
        s.RT = Trigger(s.RT, (float)p.TriggerDeadzone);
        if (p.InvertLeftY) s.LY = -s.LY;
        if (p.InvertRightY) s.RY = -s.RY;
        return s;
    }

    static void Deadzone(ref float x, ref float y, float dz)
    {
        float mag = MathF.Sqrt(x * x + y * y);
        if (mag <= dz || mag <= 0) { x = y = 0; return; }
        // Rescale so movement starts from zero at the edge of the deadzone instead of jumping.
        float scaled = Math.Min(1f, (mag - dz) / (1f - dz));
        x = x / mag * scaled;
        y = y / mag * scaled;
    }

    static float Trigger(float v, float dz) => v <= dz ? 0 : Math.Min(1f, (v - dz) / (1f - dz));

    static void Merge(ref PadState into, in PadState s)
    {
        into.Buttons |= s.Buttons;
        if (Math.Abs(s.LX) + Math.Abs(s.LY) > Math.Abs(into.LX) + Math.Abs(into.LY)) { into.LX = s.LX; into.LY = s.LY; }
        if (Math.Abs(s.RX) + Math.Abs(s.RY) > Math.Abs(into.RX) + Math.Abs(into.RY)) { into.RX = s.RX; into.RY = s.RY; }
        into.LT = Math.Max(into.LT, s.LT);
        into.RT = Math.Max(into.RT, s.RT);
    }

    // ---- outputs ----

    /// <summary>Translates a physical state into the emulated controller's layout using the profile's remap.</summary>
    static PadState Remap(in PadState s, Profile p)
    {
        var o = new PadState();
        if (p.SwapSticks) { o.LX = s.RX; o.LY = s.RY; o.RX = s.LX; o.RY = s.LY; }
        else { o.LX = s.LX; o.LY = s.LY; o.RX = s.RX; o.RY = s.RY; }

        foreach (var src in PadInputs.Buttons)
        {
            float v = s.Value(src);
            if (v <= 0) continue;
            PadInput? target = p.TargetFor(src);
            if (target == null) continue;
            if (target == PadInput.LT) o.LT = Math.Max(o.LT, v);
            else if (target == PadInput.RT) o.RT = Math.Max(o.RT, v);
            else if (v >= (src is PadInput.LT or PadInput.RT ? (float)p.PressThreshold : 0.5f)) o.Set(target.Value, true);
        }
        return o;
    }

    void UpdateVirtual(Device d, in PadState s, Profile p, bool running)
    {
        VirtualPadType want = running && _vigem.Available ? p.VirtualPad : VirtualPadType.None;
        if (d.Virtual != null && d.Virtual.Type != want)
        {
            d.Virtual.Dispose();
            d.Virtual = null;
            d.FeedbackDirty = true;
        }
        if (want == VirtualPadType.None) return;

        if (d.Virtual == null)
        {
            if (_now < d.VirtualRetryAt) return;
            try
            {
                d.Virtual = _vigem.Create(want);
                _expected.Add((want, _now + 5));
            }
            catch (Exception ex)
            {
                // For example all four Xbox slots are taken. Try again in a while, not every tick.
                ViGEmError = ex.Message;
                d.VirtualRetryAt = _now + 3;
                return;
            }
        }

        try
        {
            d.Virtual.Submit(Remap(s, p));
        }
        catch (Exception ex)
        {
            ViGEmError = ex.Message;
            d.Virtual.Dispose();
            d.Virtual = null;
            d.VirtualRetryAt = _now + 3;
        }
    }

    void UpdateFeedback(Device d, Profile p, bool running, double dt)
    {
        if (d.Pad == IntPtr.Zero) return;

        // Rumble from the game, passed through to the real controller.
        ushort low = 0, high = 0;
        if (d.Virtual != null && p.Rumble)
        {
            low = (ushort)(d.Virtual.RumbleLow * 257);
            high = (ushort)(d.Virtual.RumbleHigh * 257);
        }
        d.RumbleRefresh -= dt;
        if (low != d.RumbleLow || high != d.RumbleHigh || ((low | high) != 0 && d.RumbleRefresh <= 0))
        {
            d.RumbleLow = low;
            d.RumbleHigh = high;
            d.RumbleRefresh = 0.5;
            Sdl.RumbleGamepad(d.Pad, low, high, 1000);
        }

        // Lightbar: the profile's colour wins, otherwise whatever the game asks a virtual DualShock 4 for.
        int light = running && p.LightbarEnabled ? (p.LightR << 16) | (p.LightG << 8) | p.LightB
            : d.Virtual?.GameLight ?? -1;
        if (light != d.Light && light >= 0)
            Sdl.SetGamepadLED(d.Pad, (byte)(light >> 16), (byte)(light >> 8), (byte)light);
        d.Light = light;

        if (d.FeedbackDirty)
        {
            d.FeedbackDirty = false;
            d.Light = -1;
            if (d.Type == 6)
                DualSense.SendTriggers(d.Pad, running ? p.LeftTrigger : TriggerEffect.Off, running ? p.RightTrigger : TriggerEffect.Off);
        }
    }

    void Publish(Profile p, bool running)
    {
        var views = new DeviceView[_devices.Count];
        for (int i = 0; i < views.Length; i++)
        {
            var d = _devices[i];
            string kind = d.Pad == IntPtr.Zero ? "Generic device" : d.Type switch
            {
                2 => "Xbox 360", 3 => "Xbox", 4 => "PlayStation 3", 5 => "DualShock 4", 6 => "DualSense",
                7 => "Switch Pro", 8 or 9 or 10 => "Joy-Con", _ => "Gamepad",
            };
            string output = !running ? "Idle"
                : string.Join(" + ", new[] { d.Virtual?.Describe(), p.KbmEnabled ? "Keyboard/mouse" : null }.Where(x => x != null));
            if (running && output.Length == 0) output = "No output";
            views[i] = new DeviceView(d.Id, d.Name, kind, d.Battery, output, d.Raw);
        }
        _views = views;
        _status = _devices.Count == 0 ? "No controller connected" : running ? "Running" : "Stopped";
    }
}

/// <summary>DualSense adaptive trigger effects, sent as a raw output report through SDL.</summary>
internal static unsafe class DualSense
{
    static void Fill(byte* dst, TriggerEffect e)
    {
        // Byte 0 is the effect mode, the rest are its parameters.
        switch (e)
        {
            case TriggerEffect.Off: dst[0] = 0x05; break;
            case TriggerEffect.Soft: dst[0] = 0x01; dst[1] = 0x20; dst[2] = 0x40; break;         // resistance: start, force
            case TriggerEffect.Medium: dst[0] = 0x01; dst[1] = 0x20; dst[2] = 0x90; break;
            case TriggerEffect.Hard: dst[0] = 0x01; dst[1] = 0x10; dst[2] = 0xFF; break;
            case TriggerEffect.WeaponBreak: dst[0] = 0x02; dst[1] = 0x50; dst[2] = 0x90; dst[3] = 0xFF; break;   // section: start, end, force
            case TriggerEffect.Pulse: dst[0] = 0x06; dst[1] = 30; dst[2] = 0xC0; dst[3] = 0x20; break;           // vibration: Hz, strength, start
        }
    }

    public static void SendTriggers(IntPtr pad, TriggerEffect left, TriggerEffect right)
    {
        const int Size = 47;               // DS5EffectsState_t
        byte* data = stackalloc byte[Size];
        new Span<byte>(data, Size).Clear();
        data[0] = 0x04 | 0x08;             // enable bits: right trigger effect, left trigger effect
        Fill(data + 10, right);
        Fill(data + 21, left);
        Sdl.SendGamepadEffect(pad, data, Size);
    }
}

/// <summary>Tells real controllers apart from the virtual ones ViGEmBus creates.</summary>
internal static class DeviceTree
{
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    static extern int CM_Locate_DevNodeW(out uint devInst, string deviceId, uint flags);

    [DllImport("cfgmgr32.dll")]
    static extern int CM_Get_Parent(out uint parent, uint devInst, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    static extern int CM_Get_DevNode_Registry_PropertyW(uint devInst, uint property, out uint regType, byte[] buffer, ref uint length, uint flags);

    const uint CM_DRP_SERVICE = 0x5;

    /// <summary>Walks up the device tree from an SDL device path looking for the ViGEmBus driver.</summary>
    public static bool IsVirtual(string path)
    {
        // \\?\HID#VID_045E&PID_028E&IG_00#7&abc&0&0000#{guid}  ->  HID\VID_045E&PID_028E&IG_00\7&abc&0&0000
        if (!path.StartsWith(@"\\?\")) return false;
        string id = path[4..];
        int guid = id.LastIndexOf("#{", StringComparison.Ordinal);
        if (guid > 0) id = id[..guid];
        id = id.Replace('#', '\\');

        if (CM_Locate_DevNodeW(out uint node, id, 0) != 0) return false;
        var buffer = new byte[512];
        for (int depth = 0; depth < 8; depth++)
        {
            uint len = (uint)buffer.Length;
            if (CM_Get_DevNode_Registry_PropertyW(node, CM_DRP_SERVICE, out _, buffer, ref len, 0) == 0 && len >= 2)
            {
                string service = System.Text.Encoding.Unicode.GetString(buffer, 0, (int)len).TrimEnd('\0');
                if (service.Equals("ViGEmBus", StringComparison.OrdinalIgnoreCase)) return true;
            }
            if (CM_Get_Parent(out node, node, 0) != 0) break;
        }
        return false;
    }
}
