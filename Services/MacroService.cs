using System.Runtime.InteropServices;

namespace WidgetDesk.Services;

/// <summary>
/// Sends key combinations to the foreground app, e.g. "CTRL+SHIFT+S",
/// "WIN+L", "PLAYPAUSE". Used by the mouse-profile and stream-deck widgets.
/// </summary>
internal static class MacroService
{
    private const uint InputKeyboard = 1;
    private const uint KeyEventKeyUp = 0x0002;
    private const uint KeyEventScanCode = 0x0008;

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion data;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public KEYBDINPUT keyboard;
        [FieldOffset(0)] public MOUSEINPUT mouse;
        [FieldOffset(0)] public HARDWAREINPUT hardware;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort virtualKey;
        public ushort scanCode;
        public uint flags;
        public uint time;
        public IntPtr extraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint flags;
        public uint time;
        public IntPtr extraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HARDWAREINPUT
    {
        public uint message;
        public ushort paramL;
        public ushort paramH;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint inputCount, INPUT[] inputs, int size);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint code, uint mapType);

    public static void Execute(string macro)
    {
        if (string.IsNullOrWhiteSpace(macro)) return;

        var tokens = macro.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0) return;

        var modifiers = new List<byte>();
        for (var i = 0; i < tokens.Length - 1; i++)
        {
            var vk = VirtualKey(tokens[i]);
            if (vk != 0) modifiers.Add(vk);
        }

        var key = VirtualKey(tokens[^1]);
        if (key == 0) return;

        try
        {
            var inputs = new List<INPUT>(modifiers.Count * 2 + 2);

            foreach (var modifier in modifiers)
            {
                inputs.Add(KeyInput(modifier, up: false));
            }

            inputs.Add(KeyInput(key, up: false));
            inputs.Add(KeyInput(key, up: true));

            for (var i = modifiers.Count - 1; i >= 0; i--)
            {
                inputs.Add(KeyInput(modifiers[i], up: true));
            }

            SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<INPUT>());
        }
        catch (Exception ex)
        {
            Log.Write("macro failed: " + ex.Message);
        }
    }

    private static INPUT KeyInput(byte virtualKey, bool up)
    {
        var scan = (ushort)MapVirtualKey(virtualKey, 0);
        return new INPUT
        {
            type = InputKeyboard,
            data = new InputUnion
            {
                keyboard = new KEYBDINPUT
                {
                    virtualKey = 0,
                    scanCode = scan,
                    flags = KeyEventScanCode | (up ? KeyEventKeyUp : 0),
                    time = 0,
                    extraInfo = IntPtr.Zero,
                },
            },
        };
    }

    private static byte VirtualKey(string token)
    {
        var value = token.Trim().ToUpperInvariant();

        if (value.StartsWith('F') && int.TryParse(value[1..], out var f) && f is >= 1 and <= 24)
        {
            return (byte)(0x70 + f - 1);
        }

        if (value.Length == 1)
        {
            var c = value[0];
            if (c is >= 'A' and <= 'Z' or >= '0' and <= '9')
            {
                return (byte)c;
            }
        }

        return value switch
        {
            "CTRL" or "CONTROL" => 0x11,
            "SHIFT" => 0x10,
            "ALT" => 0x12,
            "WIN" or "LWIN" => 0x5B,
            "TAB" => 0x09,
            "ESC" or "ESCAPE" => 0x1B,
            "ENTER" or "RETURN" => 0x0D,
            "SPACE" => 0x20,
            "BACKSPACE" or "BACK" => 0x08,
            "DELETE" or "DEL" => 0x2E,
            "INSERT" => 0x2D,
            "HOME" => 0x24,
            "END" => 0x23,
            "PAGEUP" => 0x21,
            "PAGEDOWN" => 0x22,
            "LEFT" => 0x25,
            "UP" => 0x26,
            "RIGHT" => 0x27,
            "DOWN" => 0x28,
            "PRINTSCREEN" or "SNAPSHOT" => 0x2C,
            "PLAYPAUSE" => 0xB3,
            "NEXTTRACK" or "NEXT" => 0xB0,
            "PREVTRACK" or "PREV" => 0xB1,
            "STOP" => 0xB2,
            "MUTE" => 0xAD,
            "VOLUP" => 0xAF,
            "VOLDOWN" => 0xAE,
            _ => 0,
        };
    }
}
