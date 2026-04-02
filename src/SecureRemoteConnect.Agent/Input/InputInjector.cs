using System.Runtime.InteropServices;

namespace SecureRemoteConnect.Agent.Input;

/// <summary>
/// Injects mouse and keyboard input using Win32 SendInput via P/Invoke.
/// </summary>
public sealed class InputInjector
{
    private readonly ILogger<InputInjector> _logger;

    public InputInjector(ILogger<InputInjector> logger)
    {
        _logger = logger;
    }

    #region Win32 Constants

    private const int INPUT_MOUSE = 0;
    private const int INPUT_KEYBOARD = 1;

    private const uint MOUSEEVENTF_MOVE = 0x0001;
    private const uint MOUSEEVENTF_ABSOLUTE = 0x8000;
    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;
    private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
    private const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
    private const uint MOUSEEVENTF_MIDDLEUP = 0x0040;
    private const uint MOUSEEVENTF_WHEEL = 0x0800;

    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;

    #endregion

    #region Win32 Structs

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public int mouseData;
        public uint dwFlags;
        public uint time;
        public nint dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public nint dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HARDWAREINPUT
    {
        public uint uMsg;
        public ushort wParamL;
        public ushort wParamH;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct INPUT_UNION
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public HARDWAREINPUT hi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public int type;
        public INPUT_UNION u;
    }

    #endregion

    #region P/Invoke

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    #endregion

    #region JS KeyCode -> Windows VK Mapping

    /// <summary>
    /// Maps JavaScript keyCode values to Windows Virtual Key codes.
    /// For most standard keys the values are identical, but this dictionary
    /// provides an explicit, auditable mapping.
    /// </summary>
    private static readonly Dictionary<ushort, ushort> JsKeyToVk = BuildKeyMap();

    private static Dictionary<ushort, ushort> BuildKeyMap()
    {
        var map = new Dictionary<ushort, ushort>();

        // Letters A-Z: JS 65-90 -> VK 0x41-0x5A (identical)
        for (ushort i = 65; i <= 90; i++)
            map[i] = i;

        // Digits 0-9: JS 48-57 -> VK 0x30-0x39 (identical)
        for (ushort i = 48; i <= 57; i++)
            map[i] = i;

        // F1-F12: JS 112-123 -> VK 0x70-0x7B (identical)
        for (ushort i = 112; i <= 123; i++)
            map[i] = i;

        // Arrow keys: JS 37-40 -> VK_LEFT(0x25)-VK_DOWN(0x28) (identical)
        for (ushort i = 37; i <= 40; i++)
            map[i] = i;

        // Special keys (JS keyCode -> Windows VK, identical values)
        map[13] = 0x0D;   // Enter -> VK_RETURN
        map[27] = 0x1B;   // Escape -> VK_ESCAPE
        map[9] = 0x09;    // Tab -> VK_TAB
        map[8] = 0x08;    // Backspace -> VK_BACK
        map[46] = 0x2E;   // Delete -> VK_DELETE
        map[36] = 0x24;   // Home -> VK_HOME
        map[35] = 0x23;   // End -> VK_END
        map[33] = 0x21;   // PageUp -> VK_PRIOR
        map[34] = 0x22;   // PageDown -> VK_NEXT
        map[32] = 0x20;   // Space -> VK_SPACE
        map[16] = 0x10;   // Shift -> VK_SHIFT
        map[17] = 0x11;   // Control -> VK_CONTROL
        map[18] = 0x12;   // Alt -> VK_MENU
        map[20] = 0x14;   // CapsLock -> VK_CAPITAL
        map[91] = 0x5B;   // Windows key -> VK_LWIN

        return map;
    }

    /// <summary>
    /// Extended keys that require the KEYEVENTF_EXTENDEDKEY flag.
    /// </summary>
    private static readonly HashSet<ushort> ExtendedKeys =
    [
        0x25, 0x26, 0x27, 0x28,  // Arrow keys
        0x2E,                     // Delete
        0x24,                     // Home
        0x23,                     // End
        0x21, 0x22,               // PageUp, PageDown
        0x5B,                     // Windows key
    ];

    #endregion

    /// <summary>
    /// Injects the given input message into the OS input stream via SendInput.
    /// </summary>
    public void InjectInput(InputMessage msg)
    {
        switch (msg.Type)
        {
            case InputType.MouseMove:
                InjectMouseMove(msg.X, msg.Y);
                break;

            case InputType.MouseDown:
                InjectMouseButton(msg.X, msg.Y, msg.Button, down: true);
                break;

            case InputType.MouseUp:
                InjectMouseButton(msg.X, msg.Y, msg.Button, down: false);
                break;

            case InputType.KeyDown:
                InjectKeyboard(msg.KeyCode, down: true);
                break;

            case InputType.KeyUp:
                InjectKeyboard(msg.KeyCode, down: false);
                break;

            case InputType.MouseScroll:
                InjectMouseScroll(msg.X, msg.Y, msg.ScrollDelta);
                break;

            default:
                _logger.LogWarning("Unknown input type: {Type}", msg.Type);
                break;
        }
    }

    private void InjectMouseMove(ushort x, ushort y)
    {
        var input = new INPUT
        {
            type = INPUT_MOUSE,
            u = new INPUT_UNION
            {
                mi = new MOUSEINPUT
                {
                    dx = x,
                    dy = y,
                    dwFlags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE,
                }
            }
        };

        SendSingleInput(input);
    }

    private void InjectMouseButton(ushort x, ushort y, byte button, bool down)
    {
        uint flags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE;

        flags |= (button, down) switch
        {
            (0, true) => MOUSEEVENTF_LEFTDOWN,
            (0, false) => MOUSEEVENTF_LEFTUP,
            (1, true) => MOUSEEVENTF_MIDDLEDOWN,
            (1, false) => MOUSEEVENTF_MIDDLEUP,
            (2, true) => MOUSEEVENTF_RIGHTDOWN,
            (2, false) => MOUSEEVENTF_RIGHTUP,
            _ => 0u
        };

        var input = new INPUT
        {
            type = INPUT_MOUSE,
            u = new INPUT_UNION
            {
                mi = new MOUSEINPUT
                {
                    dx = x,
                    dy = y,
                    dwFlags = flags,
                }
            }
        };

        SendSingleInput(input);
    }

    private void InjectMouseScroll(ushort x, ushort y, short scrollDelta)
    {
        var input = new INPUT
        {
            type = INPUT_MOUSE,
            u = new INPUT_UNION
            {
                mi = new MOUSEINPUT
                {
                    dx = x,
                    dy = y,
                    mouseData = scrollDelta,
                    dwFlags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_WHEEL,
                }
            }
        };

        SendSingleInput(input);
    }

    private void InjectKeyboard(ushort jsKeyCode, bool down)
    {
        if (!JsKeyToVk.TryGetValue(jsKeyCode, out ushort vk))
        {
            _logger.LogWarning("Unmapped JavaScript keyCode: {KeyCode}", jsKeyCode);
            return;
        }

        uint flags = 0;
        if (!down)
            flags |= KEYEVENTF_KEYUP;
        if (ExtendedKeys.Contains(vk))
            flags |= KEYEVENTF_EXTENDEDKEY;

        var input = new INPUT
        {
            type = INPUT_KEYBOARD,
            u = new INPUT_UNION
            {
                ki = new KEYBDINPUT
                {
                    wVk = vk,
                    dwFlags = flags,
                }
            }
        };

        SendSingleInput(input);
    }

    private void SendSingleInput(INPUT input)
    {
        var inputs = new[] { input };
        uint sent = SendInput(1, inputs, Marshal.SizeOf<INPUT>());

        if (sent != 1)
        {
            int error = Marshal.GetLastWin32Error();
            _logger.LogError("SendInput failed. Win32 error: {ErrorCode}", error);
        }
    }
}
