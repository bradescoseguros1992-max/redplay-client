using Microsoft.Win32;
using RedPlayGamesLauncher.Models;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace RedPlayGamesLauncher.Services;

public static class GameLauncherService
{
    private static readonly Regex NicknamePattern = new(@"^[A-Za-z0-9_\[\]{}().-]{3,24}$", RegexOptions.Compiled);

    public static Process Start(string gameDirectory, string nickname)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("O launcher de jogo só pode iniciar o cliente SA-MP no Windows.");

        if (!NicknamePattern.IsMatch(nickname))
            throw new ArgumentException("Use um nickname de 3 a 24 caracteres: letras, números, _ - . ( ) [ ] ou { }.", nameof(nickname));

        var root = Path.GetFullPath(gameDirectory);
        var sampPath = Path.Combine(root, "samp.exe");
        if (!File.Exists(sampPath) || !File.Exists(Path.Combine(root, "gta_sa.exe")))
            throw new FileNotFoundException("Não encontrei samp.exe e gta_sa.exe na pasta selecionada.");

        using (var key = Registry.CurrentUser.CreateSubKey(@"Software\SAMP", writable: true))
        {
            key?.SetValue("gta_sa_exe", Path.Combine(root, "gta_sa.exe"), RegistryValueKind.String);
            key?.SetValue("PlayerName", nickname, RegistryValueKind.String);
        }

        var process = Process.Start(new ProcessStartInfo
        {
            FileName = sampPath,
            Arguments = "149.56.41.51:7770",
            WorkingDirectory = root,
            UseShellExecute = true
        });
        return process ?? throw new InvalidOperationException("O Windows não iniciou samp.exe.");
    }
}
