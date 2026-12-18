using System.Diagnostics;
using System.Runtime.InteropServices;
using RedPlayGamesLauncher.Models;

namespace RedPlayGamesLauncher.Services;

public sealed class BindService : IDisposable
{
    private static readonly string[] ShortcutLetters =
        ["X", "Z", "C", "V", "G", "H", "K", "L", "M", "N", "O", "P", "Q", "R", "U", "Y"];

    public static IReadOnlyList<string> SupportedKeyNames { get; } =
        Enumerable.Range(0, 10).Select(number => number.ToString())
            .Concat(Enumerable.Range(0, 10).Select(number => $"NumPad{number}"))
            .Concat(Enumerable.Range(2, 11).Select(number => $"F{number}"))
            .Concat(ShortcutLetters)
            .Concat(["Insert", "Delete", "Home", "End"])
            .ToArray();

    private CancellationTokenSource? _cancellation;
    private Task? _worker;
    private volatile bool _radialMenuVisible;

    public event Action? RadialMenuRequested;
    public event Action? RadialMenuCloseRequested;

    public void Start(IEnumerable<HotkeyBind> binds, string radialMenuKey = "Z")
    {
        Stop();
        if (!OperatingSystem.IsWindows())
            return;

        var mappings = binds
            .Select(bind =>
            {
                var parsed = TryParseVirtualKey(bind.Key, out var key);
                return (Bind: bind, Key: parsed ? key : 0);
            })
            .Where(item => item.Key != 0 && IsAllowedCommand(item.Bind.Command))
            .GroupBy(item => item.Key)
            .Select(group => group.First())
            .ToArray();

        var radialKey = TryParseRadialVirtualKey(radialMenuKey, out var parsedRadialKey)
            ? parsedRadialKey
            : 0x5A;

        _cancellation = new CancellationTokenSource();
        var token = _cancellation.Token;
        _worker = Task.Run(async () =>
        {
            var keyStates = new Dictionary<int, bool>();
            var chatOpenKeys = new HashSet<int> { 0x54, 0x75, 0xBF, 0xC1 };
            var chatCloseKeys = new HashSet<int> { 0x0D, 0x1B };
            var keysToPoll = mappings.Select(item => item.Key)
                .Append(radialKey)
                .Append(0x04)
                .Append(0x02)
                .Concat(chatOpenKeys)
                .Concat(chatCloseKeys)
                .Distinct()
                .ToArray();
            var chatOpen = false;

            while (!token.IsCancellationRequested)
            {
                try
                {
                    var gameFocused = IsGameWindowForeground();
                    var pressedNow = new HashSet<int>();
                    foreach (var key in keysToPoll)
                    {
                        var down = (GetAsyncKeyState(key) & 0x8000) != 0;
                        var wasDown = keyStates.TryGetValue(key, out var previous) && previous;
                        keyStates[key] = down;
                        if (down && !wasDown)
                            pressedNow.Add(key);
                    }

                    if (_radialMenuVisible)
                    {
                        if (pressedNow.Contains(radialKey) ||
                            pressedNow.Contains(0x1B) ||
                            pressedNow.Contains(0x02))
                        {
                            RadialMenuCloseRequested?.Invoke();
                        }
                    }
                    else if (gameFocused)
                    {
                        var f6Mapping = mappings.FirstOrDefault(item => item.Key == 0x75);
                        var f6TriggeredWithBind = !chatOpen &&
                            f6Mapping.Key == 0x75 &&
                            pressedNow.Contains(0x75);

                        if (f6TriggeredWithBind)
                        {
                            chatOpen = true;
                            if (await TypeCommandAsync(f6Mapping.Bind.Command, token, chatAlreadyOpen: true))
                                chatOpen = false;
                        }
                        else if (pressedNow.Any(chatOpenKeys.Contains))
                        {
                            chatOpen = true;
                        }

                        if (pressedNow.Any(chatCloseKeys.Contains))
                            chatOpen = false;

                        if (!chatOpen && !f6TriggeredWithBind &&
                                 pressedNow.Contains(radialKey))
                        {
                            _radialMenuVisible = true;
                            RadialMenuRequested?.Invoke();
                        }

                        if (!chatOpen && !f6TriggeredWithBind && !_radialMenuVisible)
                        {
                            foreach (var item in mappings)
                            {
                                if (!pressedNow.Contains(item.Key))
                                    continue;
                                _ = await TypeCommandAsync(item.Bind.Command, token);
                            }
                        }
                    }
                    await Task.Delay(25, token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    await Task.Delay(250, token);
                }
            }
        }, token);
    }

    public void SetRadialMenuVisible(bool visible) => _radialMenuVisible = visible;

    public Task<bool> SendCommandToGameAsync(string command, CancellationToken cancellationToken = default) =>
        TypeCommandAsync(command, cancellationToken);

    public static bool IsGameWindowForeground()
    {
        var handle = GetForegroundWindow();
        if (handle == IntPtr.Zero)
            return false;
        GetWindowThreadProcessId(handle, out var processId);
        if (processId == 0)
            return false;

        try
        {
            using var process = Process.GetProcessById((int)processId);
            return process.ProcessName.Equals("gta_sa", StringComparison.OrdinalIgnoreCase) ||
                   process.ProcessName.Equals("samp", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public void Stop()
    {
        if (_cancellation is null)
            return;
        _cancellation.Cancel();
        _cancellation.Dispose();
        _cancellation = null;
        _worker = null;
    }

    public void Dispose() => Stop();

    public static bool IsSupportedKeyName(string key) =>
        TryParseVirtualKey(key, out _);

    public static bool IsSupportedRadialKeyName(string key) =>
        key.Equals("MiddleClick", StringComparison.OrdinalIgnoreCase) ||
        TryParseVirtualKey(key, out _);

    private static bool TryParseRadialVirtualKey(string key, out int virtualKey)
    {
        if (key.Equals("MiddleClick", StringComparison.OrdinalIgnoreCase))
        {
            virtualKey = 0x04;
            return true;
        }

        return TryParseVirtualKey(key, out virtualKey);
    }

    private static bool TryParseVirtualKey(string key, out int virtualKey)
    {
        virtualKey = 0;
        if (string.IsNullOrWhiteSpace(key))
            return false;

        var normalized = key.Trim();
        if (normalized.Length == 1 && char.IsAsciiDigit(normalized[0]))
        {
            virtualKey = 0x30 + normalized[0] - '0';
            return true;
        }

        if (normalized.StartsWith("NumPad", StringComparison.OrdinalIgnoreCase) &&
            normalized.Length == 7 && char.IsAsciiDigit(normalized[6]))
        {
            virtualKey = 0x60 + normalized[6] - '0';
            return true;
        }

        if (normalized.Length > 1 && normalized[0] is 'F' or 'f' &&
            int.TryParse(normalized[1..], out var functionNumber) &&
            functionNumber is >= 2 and <= 12)
        {
            virtualKey = 0x70 + functionNumber;
            return true;
        }

        if (normalized.Length == 1)
        {
            var letter = char.ToUpperInvariant(normalized[0]);
            if (ShortcutLetters.Contains(letter.ToString(), StringComparer.Ordinal))
            {
                virtualKey = letter;
                return true;
            }
        }

        virtualKey = normalized.ToUpperInvariant() switch
        {
            "INSERT" => 0x2D,
            "DELETE" => 0x2E,
            "HOME" => 0x24,
            "END" => 0x23,
            _ => 0
        };
        return virtualKey != 0;
    }

    private static bool IsAllowedCommand(string command)
    {
        var normalized = command.StartsWith('/') ? command : "/" + command;
        return normalized.Length is > 1 and <= 65 &&
               normalized.Skip(1).All(character =>
                   char.IsAsciiLetterOrDigit(character) || character is '_' or '-' or '.' or '/');
    }

    private static async Task<bool> TypeCommandAsync(
        string command,
        CancellationToken cancellationToken,
        bool chatAlreadyOpen = false)
    {
        if (!IsGameWindowForeground())
            return false;
        if (!chatAlreadyOpen)
        {
            TapVirtualKey(0x54); // T opens the SA-MP chat box.
            await Task.Delay(90, cancellationToken);
        }
        var text = command.StartsWith('/') ? command : "/" + command;
        foreach (var character in text)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsGameWindowForeground())
                return false;
            TypeCharacter(character);
            await Task.Delay(12, cancellationToken);
        }
        if (!IsGameWindowForeground())
            return false;
        await Task.Delay(30, cancellationToken);
        TapVirtualKey(0x0D); // Enter
        return true;
    }

    private static void TypeCharacter(char character)
    {
        const uint keyEventUnicode = 0x0004;
        const uint keyEventKeyUp = 0x0002;
        var inputs = new[]
        {
            CreateUnicodeInput(character, keyEventUnicode),
            CreateUnicodeInput(character, keyEventUnicode | keyEventKeyUp)
        };
        _ = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
    }

    private static void TapVirtualKey(ushort key)
    {
        SendKey(key, keyUp: false);
        SendKey(key, keyUp: true);
    }

    private static Input CreateUnicodeInput(char character, uint flags) => new()
    {
        Type = 1,
        Union = new InputUnion
        {
            Keyboard = new KeyboardInput
            {
                ScanCode = character,
                Flags = flags
            }
        }
    };

    private static void SendKey(ushort key, bool keyUp)
    {
        var input = new Input
        {
            Type = 1,
            Union = new InputUnion
            {
                Keyboard = new KeyboardInput
                {
                    VirtualKey = key,
                    Flags = keyUp ? 0x0002u : 0u
                }
            }
        };
        _ = SendInput(1, [input], Marshal.SizeOf<Input>());
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint inputCount, Input[] inputs, int inputSize);

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputUnion Union;
    }

    [StructLayout(LayoutKind.Explicit, Size = 32)]
    private struct InputUnion
    {
        [FieldOffset(0)]
        public KeyboardInput Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort VirtualKey;
        public ushort ScanCode;
        public uint Flags;
        public uint Time;
        public UIntPtr ExtraInfo;
    }
}
