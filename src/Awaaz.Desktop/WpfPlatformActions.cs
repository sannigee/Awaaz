using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using Awaaz.Core;
using Microsoft.Win32;

namespace Awaaz.Desktop;

public sealed class WpfPlatformActions : IPlatformActions, IDisposable
{
    public Task<string?> SaveTextFileAsync(string suggestedName, string text) =>
        Application.Current.Dispatcher.InvokeAsync(() =>
        {
            var dialog = new SaveFileDialog
            {
                FileName = suggestedName,
                DefaultExt = ".txt",
                Filter = "Text file (*.txt)|*.txt|All files (*.*)|*.*",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            };
            if (dialog.ShowDialog(Application.Current.MainWindow) != true) return null;

            // UTF-8 with BOM so Notepad and Word open Urdu text correctly.
            File.WriteAllText(dialog.FileName, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            return dialog.FileName;
        }).Task;

    // ---- System-wide shortcut -------------------------------------------------------------------

    public event EventHandler? TypingHotkeyPressed;

    private const int HotkeyId = 0xA0A2;
    private const int WmHotkey = 0x0312;
    private HwndSource? _hotkeyWindow;
    private bool _registered;

    public bool SetTypingHotkey(string hotkey) => Application.Current.Dispatcher.Invoke(() =>
    {
        // A hidden message-only window receives WM_HOTKEY; it needs no visible window of Awaaz. Made with the
        // default style (visible) it took the focus from Awaaz's window, or from the app in use when Awaaz
        // started minimized, so typing went nowhere until the user clicked.
        if (_hotkeyWindow is null)
        {
            _hotkeyWindow = new HwndSource(new HwndSourceParameters("AwaazHotkey") { ParentWindow = new IntPtr(-3), WindowStyle = 0 });
            _hotkeyWindow.AddHook(OnHotkeyMessage);
        }
        if (_registered) UnregisterHotKey(_hotkeyWindow.Handle, HotkeyId);
        _registered = false;
        if (string.IsNullOrEmpty(hotkey)) return true;
        if (!TryParse(hotkey, out uint modifiers, out uint key)) return false;
        _registered = RegisterHotKey(_hotkeyWindow.Handle, HotkeyId, modifiers | ModNoRepeat, key);
        return _registered;
    });

    private IntPtr OnHotkeyMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && wParam.ToInt32() == HotkeyId)
        {
            handled = true;
            TypingHotkeyPressed?.Invoke(this, EventArgs.Empty);
        }
        return IntPtr.Zero;
    }

    private static bool TryParse(string hotkey, out uint modifiers, out uint virtualKey)
    {
        modifiers = 0;
        virtualKey = 0;
        var parts = hotkey.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        foreach (var part in parts[..^1])
        {
            modifiers |= part switch
            {
                "Ctrl" => ModControl,
                "Alt" => ModAlt,
                "Shift" => ModShift,
                "Win" => ModWin,
                _ => 0u,
            };
        }
        if (!Enum.TryParse(parts[^1], ignoreCase: true, out Key key)) return false;
        virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);
        return virtualKey != 0;
    }

    // ---- Typing into the focused app ------------------------------------------------------------

    private readonly SemaphoreSlim _typing = new(1, 1);

    public async Task<bool> TypeIntoActiveAppAsync(string text)
    {
        // Awaaz's own text box already receives the text; typing it as keys too would write it twice.
        GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
        if (pid == (uint)Environment.ProcessId || text.Length == 0) return false;

        await _typing.WaitAsync();   // keeps utterances in order
        try
        {
            // Keys typed while Ctrl/Alt/Win are still held would become shortcuts in the other app.
            for (int i = 0; i < 40 && ModifiersHeld(); i++) await Task.Delay(50);

            var inputs = new List<Input>(text.Length * 2);
            foreach (char c in text.Replace("\r\n", "\n"))
            {
                if (c == '\n')
                {
                    // Shift+Enter: a new line in chat apps (WhatsApp, Teams) instead of sending the message.
                    inputs.Add(KeyStroke(VkShift, up: false));
                    inputs.Add(KeyStroke(VkReturn, up: false));
                    inputs.Add(KeyStroke(VkReturn, up: true));
                    inputs.Add(KeyStroke(VkShift, up: true));
                }
                else
                {
                    // Unicode input: Urdu letters arrive as they are, whatever keyboard layout is active.
                    inputs.Add(Unicode(c, up: false));
                    inputs.Add(Unicode(c, up: true));
                }
            }
            var array = inputs.ToArray();
            return await Task.Run(() => SendInput((uint)array.Length, array, Marshal.SizeOf<Input>()) == array.Length);
        }
        finally
        {
            _typing.Release();
        }
    }

    private static bool ModifiersHeld() =>
        new[] { VkControl, VkMenu, VkLWin, VkRWin, VkShift }.Any(vk => (GetAsyncKeyState(vk) & 0x8000) != 0);

    private static Input Unicode(char c, bool up) => new()
    {
        Type = InputKeyboard,
        Keyboard = new KeyboardInput { Scan = c, Flags = KeyEventUnicode | (up ? KeyEventKeyUp : 0) },
    };

    private static Input KeyStroke(ushort vk, bool up) => new()
    {
        Type = InputKeyboard,
        Keyboard = new KeyboardInput { Vk = vk, Flags = up ? KeyEventKeyUp : 0 },
    };

    // ---- "Listening" note -----------------------------------------------------------------------

    private ListeningIndicator? _indicator;

    public void ShowTypingStatus(string? status) => Application.Current.Dispatcher.InvokeAsync(() =>
    {
        if (status is null)
        {
            _indicator?.Hide();
            return;
        }
        _indicator ??= new ListeningIndicator();
        _indicator.Show(status);
    });

    // ---- Urdu keyboard ---------------------------------------------------------------------------

    private IntPtr _layoutBefore;   // the keyboard to go back to when the cursor leaves an Urdu field

    public bool UseUrduKeyboard(bool urdu)
    {
        IntPtr urduLayout = FindUrduLayout();
        if (urduLayout == IntPtr.Zero)
        {
            _layoutBefore = IntPtr.Zero;
            return false;
        }

        // The keyboard is switched for the window with the cursor. Inside Awaaz that is WebView2's window,
        // which belongs to another process, so the switch is requested with a message, as the Windows
        // language bar does; Windows then also applies it to other apps unless they keep their own keyboard.
        IntPtr focus = FocusedWindow();
        if (focus == IntPtr.Zero) return true;
        IntPtr current = GetKeyboardLayout(GetWindowThreadProcessId(focus, out _));
        if (urdu)
        {
            if (!IsUrdu(current))
            {
                _layoutBefore = current;
                PostMessage(focus, WmInputLangChangeRequest, IntPtr.Zero, urduLayout);
            }
        }
        else if (_layoutBefore != IntPtr.Zero)
        {
            // Only undo Awaaz's own switch: a keyboard the user picked meanwhile stays.
            if (IsUrdu(current) || current == _layoutBefore)
                PostMessage(focus, WmInputLangChangeRequest, IntPtr.Zero, _layoutBefore);
            _layoutBefore = IntPtr.Zero;
        }
        return true;
    }

    /// <summary>Puts the keyboard back if Awaaz closes while the cursor is in an Urdu field.</summary>
    public void Dispose()
    {
        if (_layoutBefore == IntPtr.Zero) return;
        UseUrduKeyboard(false);
    }

    // LANGID is the low word of a keyboard layout handle; its low 10 bits are the primary language.
    private const int LangUrdu = 0x20;

    private static bool IsUrdu(IntPtr layout) => (layout.ToInt64() & 0x3FF) == LangUrdu;

    /// <summary>The first Urdu keyboard the user has installed in Windows (standard or phonetic), or zero.</summary>
    private static IntPtr FindUrduLayout()
    {
        int count = GetKeyboardLayoutList(0, null);
        var layouts = new IntPtr[count];
        count = GetKeyboardLayoutList(count, layouts);
        return layouts.Take(count).FirstOrDefault(IsUrdu);
    }

    private static IntPtr FocusedWindow()
    {
        IntPtr foreground = GetForegroundWindow();
        if (foreground == IntPtr.Zero) return IntPtr.Zero;
        var info = new GuiThreadInfo { Size = Marshal.SizeOf<GuiThreadInfo>() };
        return GetGUIThreadInfo(GetWindowThreadProcessId(foreground, out _), ref info) && info.Focus != IntPtr.Zero
            ? info.Focus
            : foreground;
    }

    // ---- Win32 ----------------------------------------------------------------------------------

    private const uint WmInputLangChangeRequest = 0x0050;
    private const uint ModAlt = 0x1, ModControl = 0x2, ModShift = 0x4, ModWin = 0x8, ModNoRepeat = 0x4000;
    private const uint InputKeyboard = 1, KeyEventKeyUp = 0x2, KeyEventUnicode = 0x4;
    private const ushort VkShift = 0x10, VkControl = 0x11, VkMenu = 0x12, VkReturn = 0x0D, VkLWin = 0x5B, VkRWin = 0x5C;

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort Vk;
        public ushort Scan;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    // INPUT is a tagged union; the mouse variant is the largest, so the union is padded to its size.
    [StructLayout(LayoutKind.Explicit)]
    private struct Input
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public KeyboardInput Keyboard;
        [FieldOffset(8)] private MouseInputPadding _padding;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInputPadding
    {
        public int X, Y;
        public uint Data, Flags, Time;
        public IntPtr ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, Input[] inputs, int size);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vk);

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public int Size;
        public uint Flags;
        public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public int CaretLeft, CaretTop, CaretRight, CaretBottom;
    }

    [DllImport("user32.dll")]
    private static extern bool GetGUIThreadInfo(uint threadId, ref GuiThreadInfo info);

    [DllImport("user32.dll")]
    private static extern IntPtr GetKeyboardLayout(uint threadId);

    [DllImport("user32.dll")]
    private static extern int GetKeyboardLayoutList(int count, IntPtr[]? layouts);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
}
