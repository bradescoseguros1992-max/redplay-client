using System.Runtime.InteropServices;
using Avalonia.Controls;

namespace RedPlayGamesLauncher.Services;

internal static class NativeTrayNotificationService
{
    private const uint NotifyAdd = 0x00000000;
    private const uint NotifyModify = 0x00000001;
    private const uint NotifyDelete = 0x00000002;
    private const uint FlagIcon = 0x00000002;
    private const uint FlagTip = 0x00000004;
    private const uint FlagInfo = 0x00000010;
    private const uint InfoIcon = 0x00000001;
    private const uint MessageBeepInformation = 0x00000040;
    private const uint ApplicationIconId = 32512;
    private const uint TemporaryIconId = 0x525047;

    public static void Show(Window owner, string title, string message)
    {
        if (!OperatingSystem.IsWindows())
            return;

        var ownerHandle = owner.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (ownerHandle == IntPtr.Zero)
            return;

        var icon = LoadIconW(IntPtr.Zero, new IntPtr(ApplicationIconId));
        var data = new NotifyIconData
        {
            Size = (uint)Marshal.SizeOf<NotifyIconData>(),
            Window = ownerHandle,
            IconHandle = icon,
            Id = TemporaryIconId,
            Flags = FlagIcon | FlagTip,
            Tip = "Brasil Play Red",
            Info = "",
            InfoTitle = ""
        };

        try
        {
            _ = Shell_NotifyIconW(NotifyAdd, ref data);
            data.Flags = FlagInfo | FlagTip;
            data.InfoTitle = Limit(title, 63);
            data.Info = Limit(message, 255);
            data.InfoFlags = InfoIcon;
            _ = Shell_NotifyIconW(NotifyModify, ref data);
            _ = MessageBeep(MessageBeepInformation);

            _ = Task.Run(async () =>
            {
                await Task.Delay(TimeSpan.FromSeconds(8));
                _ = Shell_NotifyIconW(NotifyDelete, ref data);
            });
        }
        catch
        {
            _ = Shell_NotifyIconW(NotifyDelete, ref data);
        }
    }

    private static string Limit(string value, int maxLength)
    {
        var text = value.Trim();
        return text.Length <= maxLength ? text : text[..maxLength];
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint Size;
        public IntPtr Window;
        public uint Id;
        public uint Flags;
        public uint CallbackMessage;
        public IntPtr IconHandle;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Tip;
        public uint State;
        public uint StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string Info;
        public uint TimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string InfoTitle;
        public uint InfoFlags;
        public Guid GuidItem;
        public IntPtr BalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "Shell_NotifyIconW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIconW(uint message, ref NotifyIconData data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "LoadIconW")]
    private static extern IntPtr LoadIconW(IntPtr instance, IntPtr iconName);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MessageBeep(uint type);
}
