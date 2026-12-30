using System.Runtime.InteropServices;

namespace BluntDSX;

/// <summary>Minimal hand-written bindings for the parts of SDL3 this app uses.</summary>
internal static unsafe class Sdl
{
    const string Lib = "SDL3";
    const CallingConvention CC = CallingConvention.Cdecl;

    public const uint INIT_JOYSTICK = 0x200, INIT_GAMEPAD = 0x2000, INIT_EVENTS = 0x4000;

    // Gamepad buttons
    public const int BtnSouth = 0, BtnEast = 1, BtnWest = 2, BtnNorth = 3, BtnBack = 4, BtnGuide = 5, BtnStart = 6,
        BtnLeftStick = 7, BtnRightStick = 8, BtnLeftShoulder = 9, BtnRightShoulder = 10,
        BtnDUp = 11, BtnDDown = 12, BtnDLeft = 13, BtnDRight = 14, BtnMisc1 = 15,
        BtnRightPaddle1 = 16, BtnLeftPaddle1 = 17, BtnRightPaddle2 = 18, BtnLeftPaddle2 = 19, BtnTouchpad = 20;

    // Gamepad axes
    public const int AxLeftX = 0, AxLeftY = 1, AxRightX = 2, AxRightY = 3, AxLeftTrigger = 4, AxRightTrigger = 5;

    [DllImport(Lib, CallingConvention = CC, EntryPoint = "SDL_SetHint")]
    [return: MarshalAs(UnmanagedType.I1)]
    public static extern bool SetHint([MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string value);

    [DllImport(Lib, CallingConvention = CC, EntryPoint = "SDL_Init")]
    [return: MarshalAs(UnmanagedType.I1)]
    public static extern bool Init(uint flags);

    [DllImport(Lib, CallingConvention = CC, EntryPoint = "SDL_Quit")]
    public static extern void Quit();

    [DllImport(Lib, CallingConvention = CC, EntryPoint = "SDL_PumpEvents")]
    public static extern void PumpEvents();

    [DllImport(Lib, CallingConvention = CC, EntryPoint = "SDL_FlushEvents")]
    public static extern void FlushEvents(uint minType, uint maxType);

    [DllImport(Lib, CallingConvention = CC, EntryPoint = "SDL_GetError")]
    static extern IntPtr GetErrorPtr();
    public static string GetError() => Marshal.PtrToStringUTF8(GetErrorPtr()) ?? "";

    [DllImport(Lib, CallingConvention = CC, EntryPoint = "SDL_free")]
    public static extern void Free(IntPtr mem);

    // ---- joysticks (every device, gamepad or not) ----
    [DllImport(Lib, CallingConvention = CC, EntryPoint = "SDL_GetJoysticks")]
    static extern IntPtr GetJoysticksPtr(out int count);

    public static uint[] GetJoysticks()
    {
        IntPtr p = GetJoysticksPtr(out int count);
        if (p == IntPtr.Zero) return [];
        var ids = new uint[count];
        for (int i = 0; i < count; i++) ids[i] = (uint)Marshal.ReadInt32(p, i * 4);
        Free(p);
        return ids;
    }

    [DllImport(Lib, CallingConvention = CC, EntryPoint = "SDL_IsGamepad")]
    [return: MarshalAs(UnmanagedType.I1)]
    public static extern bool IsGamepad(uint id);

    [DllImport(Lib, CallingConvention = CC, EntryPoint = "SDL_GetJoystickPathForID")]
    static extern IntPtr GetJoystickPathForIDPtr(uint id);
    public static string GetJoystickPathForID(uint id) => Marshal.PtrToStringUTF8(GetJoystickPathForIDPtr(id)) ?? "";

    [DllImport(Lib, CallingConvention = CC, EntryPoint = "SDL_GetJoystickNameForID")]
    static extern IntPtr GetJoystickNameForIDPtr(uint id);
    public static string GetJoystickNameForID(uint id) => Marshal.PtrToStringUTF8(GetJoystickNameForIDPtr(id)) ?? "";

    [DllImport(Lib, CallingConvention = CC, EntryPoint = "SDL_GetJoystickVendorForID")]
    public static extern ushort GetJoystickVendorForID(uint id);

    [DllImport(Lib, CallingConvention = CC, EntryPoint = "SDL_GetJoystickProductForID")]
    public static extern ushort GetJoystickProductForID(uint id);

    [DllImport(Lib, CallingConvention = CC, EntryPoint = "SDL_GetJoystickPlayerIndexForID")]
    public static extern int GetJoystickPlayerIndexForID(uint id);

    [DllImport(Lib, CallingConvention = CC, EntryPoint = "SDL_OpenJoystick")]
    public static extern IntPtr OpenJoystick(uint id);

    [DllImport(Lib, CallingConvention = CC, EntryPoint = "SDL_CloseJoystick")]
    public static extern void CloseJoystick(IntPtr joy);

    [DllImport(Lib, CallingConvention = CC, EntryPoint = "SDL_JoystickConnected")]
    [return: MarshalAs(UnmanagedType.I1)]
    public static extern bool JoystickConnected(IntPtr joy);

    [DllImport(Lib, CallingConvention = CC, EntryPoint = "SDL_GetNumJoystickAxes")]
    public static extern int GetNumJoystickAxes(IntPtr joy);

    [DllImport(Lib, CallingConvention = CC, EntryPoint = "SDL_GetNumJoystickButtons")]
    public static extern int GetNumJoystickButtons(IntPtr joy);

    [DllImport(Lib, CallingConvention = CC, EntryPoint = "SDL_GetNumJoystickHats")]
    public static extern int GetNumJoystickHats(IntPtr joy);

    [DllImport(Lib, CallingConvention = CC, EntryPoint = "SDL_GetJoystickAxis")]
    public static extern short GetJoystickAxis(IntPtr joy, int axis);

    [DllImport(Lib, CallingConvention = CC, EntryPoint = "SDL_GetJoystickButton")]
    [return: MarshalAs(UnmanagedType.I1)]
    public static extern bool GetJoystickButton(IntPtr joy, int button);

    [DllImport(Lib, CallingConvention = CC, EntryPoint = "SDL_GetJoystickHat")]
    public static extern byte GetJoystickHat(IntPtr joy, int hat);

    [DllImport(Lib, CallingConvention = CC, EntryPoint = "SDL_RumbleJoystick")]
    [return: MarshalAs(UnmanagedType.I1)]
    public static extern bool RumbleJoystick(IntPtr joy, ushort low, ushort high, uint durationMs);

    // ---- gamepads (devices SDL knows the layout of) ----
    [DllImport(Lib, CallingConvention = CC, EntryPoint = "SDL_OpenGamepad")]
    public static extern IntPtr OpenGamepad(uint id);

    [DllImport(Lib, CallingConvention = CC, EntryPoint = "SDL_CloseGamepad")]
    public static extern void CloseGamepad(IntPtr pad);

    [DllImport(Lib, CallingConvention = CC, EntryPoint = "SDL_GamepadConnected")]
    [return: MarshalAs(UnmanagedType.I1)]
    public static extern bool GamepadConnected(IntPtr pad);

    /// <summary>0 unknown, 1 standard, 2 Xbox 360, 3 Xbox One, 4 PS3, 5 PS4, 6 PS5, 7 Switch Pro, 8-10 Joy-Con.</summary>
    [DllImport(Lib, CallingConvention = CC, EntryPoint = "SDL_GetGamepadType")]
    public static extern int GetGamepadType(IntPtr pad);

    [DllImport(Lib, CallingConvention = CC, EntryPoint = "SDL_GetGamepadButton")]
    [return: MarshalAs(UnmanagedType.I1)]
    public static extern bool GetGamepadButton(IntPtr pad, int button);

    [DllImport(Lib, CallingConvention = CC, EntryPoint = "SDL_GetGamepadAxis")]
    public static extern short GetGamepadAxis(IntPtr pad, int axis);

    [DllImport(Lib, CallingConvention = CC, EntryPoint = "SDL_RumbleGamepad")]
    [return: MarshalAs(UnmanagedType.I1)]
    public static extern bool RumbleGamepad(IntPtr pad, ushort low, ushort high, uint durationMs);

    [DllImport(Lib, CallingConvention = CC, EntryPoint = "SDL_SetGamepadLED")]
    [return: MarshalAs(UnmanagedType.I1)]
    public static extern bool SetGamepadLED(IntPtr pad, byte r, byte g, byte b);

    [DllImport(Lib, CallingConvention = CC, EntryPoint = "SDL_SendGamepadEffect")]
    [return: MarshalAs(UnmanagedType.I1)]
    public static extern bool SendGamepadEffect(IntPtr pad, byte* data, int size);

    /// <summary>Returns the power state (-1 error, 0 unknown, 1 on battery, 2 no battery, 3 charging, 4 charged).</summary>
    [DllImport(Lib, CallingConvention = CC, EntryPoint = "SDL_GetGamepadPowerInfo")]
    public static extern int GetGamepadPowerInfo(IntPtr pad, out int percent);
}
