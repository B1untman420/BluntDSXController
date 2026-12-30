using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BluntDSX;

public enum VirtualPadType { None, Xbox360, DualShock4 }
public enum StickMode { Keys, Mouse, Scroll, Off }
public enum BindKind { None, Key, MouseLeft, MouseRight, MouseMiddle, MouseX1, MouseX2, WheelUp, WheelDown }
public enum TriggerEffect { Off, Soft, Medium, Hard, WeaponBreak, Pulse }

/// <summary>What a controller input does in keyboard and mouse mode.</summary>
public record struct Bind(BindKind Kind, int Vk = 0)
{
    public static Bind Key(int vk) => new(BindKind.Key, vk);

    public override readonly string ToString() => Kind switch
    {
        BindKind.None => "—",
        BindKind.Key => KeyNames.Name(Vk),
        BindKind.MouseLeft => "Left click",
        BindKind.MouseRight => "Right click",
        BindKind.MouseMiddle => "Middle click",
        BindKind.MouseX1 => "Mouse 4",
        BindKind.MouseX2 => "Mouse 5",
        BindKind.WheelUp => "Wheel up",
        BindKind.WheelDown => "Wheel down",
        _ => "?",
    };
}

public class Profile
{
    public string Name { get; set; } = "Default";

    // Output
    public VirtualPadType VirtualPad { get; set; } = VirtualPadType.Xbox360;
    public bool KbmEnabled { get; set; }
    /// <summary>Process names (without .exe) that switch to this profile when they are in the foreground.</summary>
    public string Apps { get; set; } = "";

    // Virtual controller mapping: physical control -> emulated control. Missing = same control.
    public Dictionary<PadInput, PadInput?> PadMap { get; set; } = [];
    public bool SwapSticks { get; set; }

    // Keyboard and mouse mapping
    public Dictionary<PadInput, Bind> KbmMap { get; set; } = [];
    public StickMode LeftStickMode { get; set; } = StickMode.Keys;
    public StickMode RightStickMode { get; set; } = StickMode.Mouse;
    public double MouseSpeed { get; set; } = 1400;      // pixels per second at full tilt
    public double MouseCurve { get; set; } = 1.8;       // >1 = finer control near the centre
    public double ScrollSpeed { get; set; } = 12;       // wheel notches per second at full tilt

    // Sticks and triggers
    public double LeftDeadzone { get; set; } = 0.10;
    public double RightDeadzone { get; set; } = 0.10;
    public double TriggerDeadzone { get; set; } = 0.05;
    public double PressThreshold { get; set; } = 0.5;   // how far a stick/trigger must travel to count as a key press
    public bool InvertLeftY { get; set; }
    public bool InvertRightY { get; set; }

    // Controller feedback
    public bool Rumble { get; set; } = true;
    public bool LightbarEnabled { get; set; }
    public byte LightR { get; set; } = 0;
    public byte LightG { get; set; } = 110;
    public byte LightB { get; set; } = 255;
    public TriggerEffect LeftTrigger { get; set; } = TriggerEffect.Off;
    public TriggerEffect RightTrigger { get; set; } = TriggerEffect.Off;

    public PadInput? TargetFor(PadInput source) =>
        PadMap.TryGetValue(source, out var t) ? t : (Array.IndexOf(PadInputs.Targets, source) >= 0 ? source : null);

    public Bind BindFor(PadInput source) => KbmMap.TryGetValue(source, out var b) ? b : default;

    public Profile Clone() => JsonSerializer.Deserialize<Profile>(JsonSerializer.Serialize(this, ProfileStore.Json), ProfileStore.Json)!;

    /// <summary>A sensible first/third-person layout: WASD + mouse look.</summary>
    public static Dictionary<PadInput, Bind> DefaultKbm() => new()
    {
        [PadInput.LSUp] = Bind.Key(0x57), [PadInput.LSDown] = Bind.Key(0x53),
        [PadInput.LSLeft] = Bind.Key(0x41), [PadInput.LSRight] = Bind.Key(0x44),
        [PadInput.A] = Bind.Key(0x20),            // Space
        [PadInput.B] = Bind.Key(0x43),            // C
        [PadInput.X] = Bind.Key(0x52),            // R
        [PadInput.Y] = Bind.Key(0x46),            // F
        [PadInput.LB] = Bind.Key(0x51),           // Q
        [PadInput.RB] = Bind.Key(0x45),           // E
        [PadInput.LT] = new(BindKind.MouseRight),
        [PadInput.RT] = new(BindKind.MouseLeft),
        [PadInput.Back] = Bind.Key(0x09),         // Tab
        [PadInput.Start] = Bind.Key(0x1B),        // Esc
        [PadInput.LS] = Bind.Key(0xA0),           // Left Shift
        [PadInput.RS] = Bind.Key(0xA2),           // Left Ctrl
        [PadInput.DUp] = Bind.Key(0x31), [PadInput.DRight] = Bind.Key(0x32),
        [PadInput.DDown] = Bind.Key(0x33), [PadInput.DLeft] = Bind.Key(0x34),
    };
}

public class Settings
{
    public List<Profile> Profiles { get; set; } = [];
    public string Active { get; set; } = "";
    public bool StartRunning { get; set; }
    /// <summary>The user said no to the "install the driver now?" question, so it is not asked again.</summary>
    public bool DriverOfferDeclined { get; set; }
}

public static class ProfileStore
{
    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BluntDSX");
    public static string FilePath => Path.Combine(Dir, "settings.json");

    public static Settings Load()
    {
        Settings? s = null;
        try
        {
            if (File.Exists(FilePath)) s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Json);
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            // Keep the unreadable file so nothing the user made is lost, then start fresh.
            try { File.Copy(FilePath, FilePath + ".bad", true); } catch (IOException) { }
        }
        s ??= new Settings();
        if (s.Profiles.Count == 0)
        {
            s.Profiles.Add(new Profile { Name = "Xbox 360 controller", KbmMap = Profile.DefaultKbm() });
            s.Profiles.Add(new Profile { Name = "DualShock 4 controller", VirtualPad = VirtualPadType.DualShock4, KbmMap = Profile.DefaultKbm() });
            s.Profiles.Add(new Profile { Name = "Keyboard + mouse (no controller support)", VirtualPad = VirtualPadType.None, KbmEnabled = true, KbmMap = Profile.DefaultKbm() });
        }
        return s;
    }

    public static void Save(Settings s)
    {
        Directory.CreateDirectory(Dir);
        string tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(s, Json));
        File.Move(tmp, FilePath, true);
    }
}

public static class KeyNames
{
    public static string Name(int vk)
    {
        var key = System.Windows.Input.KeyInterop.KeyFromVirtualKey(vk);
        return key switch
        {
            System.Windows.Input.Key.None => $"Key {vk}",
            >= System.Windows.Input.Key.D0 and <= System.Windows.Input.Key.D9 => ((int)key - (int)System.Windows.Input.Key.D0).ToString(),
            System.Windows.Input.Key.LeftShift => "Left Shift",
            System.Windows.Input.Key.RightShift => "Right Shift",
            System.Windows.Input.Key.LeftCtrl => "Left Ctrl",
            System.Windows.Input.Key.RightCtrl => "Right Ctrl",
            System.Windows.Input.Key.LeftAlt => "Left Alt",
            System.Windows.Input.Key.RightAlt => "Right Alt",
            System.Windows.Input.Key.Return => "Enter",
            System.Windows.Input.Key.Escape => "Esc",
            System.Windows.Input.Key.Back => "Backspace",
            System.Windows.Input.Key.Next => "Page Down",
            System.Windows.Input.Key.Prior => "Page Up",
            System.Windows.Input.Key.Capital => "Caps Lock",
            _ => key.ToString(),
        };
    }
}
