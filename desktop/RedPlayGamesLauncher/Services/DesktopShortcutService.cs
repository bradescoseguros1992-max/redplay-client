using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace RedPlayGamesLauncher.Services;

internal static class DesktopShortcutService
{
    private const string ShortcutName = "Brasil Play Red.lnk";

    public static void EnsureShortcut()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var executable = Environment.ProcessPath;
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (string.IsNullOrWhiteSpace(executable) || string.IsNullOrWhiteSpace(desktop))
            return;

        Directory.CreateDirectory(desktop);
        var shortcutPath = Path.Combine(desktop, ShortcutName);

        foreach (var oldShortcut in Directory.EnumerateFiles(
                     desktop,
                     "RedPlay*.lnk",
                     SearchOption.TopDirectoryOnly))
        {
            File.Delete(oldShortcut);
        }

        SaveShortcut(shortcutPath, executable);
    }

    [SupportedOSPlatform("windows")]
    private static void SaveShortcut(string shortcutPath, string executable)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell", throwOnError: true)
            ?? throw new InvalidOperationException("O Windows Script Host não está disponível.");
        var shell = Activator.CreateInstance(shellType)
            ?? throw new InvalidOperationException("Não foi possível inicializar o Windows Script Host.");

        try
        {
            var shortcut = shellType.InvokeMember(
                "CreateShortcut",
                BindingFlags.InvokeMethod,
                binder: null,
                target: shell,
                args: [shortcutPath])
                ?? throw new InvalidOperationException("Não foi possível criar o atalho do launcher.");

            try
            {
                var shortcutType = shortcut.GetType();
                SetProperty(shortcutType, shortcut, "TargetPath", executable);
                SetProperty(shortcutType, shortcut, "WorkingDirectory", Path.GetDirectoryName(executable) ?? "");
                SetProperty(shortcutType, shortcut, "Description", "Launcher oficial Brasil Play Red");
                SetProperty(shortcutType, shortcut, "IconLocation", $"{executable},0");
                shortcutType.InvokeMember(
                    "Save",
                    BindingFlags.InvokeMethod,
                    binder: null,
                    target: shortcut,
                    args: null);
                SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
            }
            finally
            {
                if (Marshal.IsComObject(shortcut))
                    Marshal.FinalReleaseComObject(shortcut);
            }
        }
        finally
        {
            if (Marshal.IsComObject(shell))
                Marshal.FinalReleaseComObject(shell);
        }
    }

    private static void SetProperty(Type type, object target, string name, object value) =>
        type.InvokeMember(
            name,
            BindingFlags.SetProperty,
            binder: null,
            target,
            args: [value]);

    [DllImport("shell32.dll", EntryPoint = "SHChangeNotify")]
    private static extern void SHChangeNotify(
        uint eventId,
        uint flags,
        IntPtr item1,
        IntPtr item2);
}
