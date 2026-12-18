using System.Text.Json;
using RedPlayGamesLauncher.Models;

namespace RedPlayGamesLauncher.Services;

public static class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    public static string LegacyRootDirectory => Path.Combine(LocalAppData, "RedPlayGames");

    public static string RootDirectory => Path.Combine(LocalAppData, "BrasilPlayRed");

    public static string SettingsPath => Path.Combine(RootDirectory, "launcher_config.json");
    public static string ManifestPath => FirstExistingPath(
        Path.Combine(RootDirectory, "integrity-baseline.json"),
        Path.Combine(LegacyRootDirectory, "integrity-baseline.json"));
    public static string QuarantineDirectory => FirstExistingPath(
        Path.Combine(RootDirectory, "Quarantine"),
        Path.Combine(LegacyRootDirectory, "Quarantine"),
        preferDirectory: true);

    public static LauncherSettings Load()
    {
        try
        {
            var sourcePath = new[]
                {
                    SettingsPath,
                    Path.Combine(LegacyRootDirectory, "launcher_config.json"),
                    Path.Combine(RootDirectory, "launcher-settings.json"),
                    Path.Combine(LegacyRootDirectory, "launcher-settings.json")
                }
                .FirstOrDefault(File.Exists);
            if (sourcePath is null)
            {
                var defaults = ApplySocialLinkDefaults(new LauncherSettings());
                Save(defaults);
                return defaults;
            }

            var settings = JsonSerializer.Deserialize<LauncherSettings>(
                               File.ReadAllText(sourcePath),
                               JsonOptions)
                           ?? new LauncherSettings();

            var legacyDefault = Path.GetFullPath(Path.Combine(LegacyRootDirectory, "GTA San Andreas"));
            if (string.Equals(
                    Path.GetFullPath(settings.GameDirectory),
                    legacyDefault,
                    StringComparison.OrdinalIgnoreCase))
            {
                var existingLegacyClient = Path.Combine(LegacyRootDirectory, "Client");
                settings.GameDirectory = Directory.Exists(existingLegacyClient)
                    ? existingLegacyClient
                    : Path.Combine(RootDirectory, "Client");
            }

            if (string.IsNullOrWhiteSpace(settings.GameDirectory))
                settings.GameDirectory = Path.Combine(RootDirectory, "Client");

            settings = ApplySocialLinkDefaults(settings);
            if (!string.Equals(sourcePath, SettingsPath, StringComparison.OrdinalIgnoreCase))
                Save(settings);
            return settings;
        }
        catch
        {
            return new LauncherSettings();
        }
    }

    public static void Save(LauncherSettings settings)
    {
        settings.SocialLinksVersion = 1;
        Directory.CreateDirectory(RootDirectory);
        var tempPath = SettingsPath + ".tmp";
        File.WriteAllText(tempPath, JsonSerializer.Serialize(settings, JsonOptions));
        File.Move(tempPath, SettingsPath, overwrite: true);
    }

    private static LauncherSettings ApplySocialLinkDefaults(LauncherSettings settings)
    {
        if (settings.SocialLinksVersion.GetValueOrDefault() < 1)
        {
            settings.InstagramUrl = LauncherSettings.OfficialInstagramUrl;
            settings.WhatsAppUrl = LauncherSettings.OfficialWhatsAppUrl;
            settings.KwaiUrl = LauncherSettings.OfficialKwaiUrl;
            settings.FacebookUrl = LauncherSettings.OfficialFacebookUrl;
            settings.TikTokUrl = LauncherSettings.OfficialTikTokUrl;
            settings.YouTubeUrl = LauncherSettings.OfficialYouTubeUrl;
            settings.SocialLinksVersion = 1;
        }

        return settings;
    }

    private static string FirstExistingPath(
        string currentPath,
        string legacyPath,
        bool preferDirectory = false)
    {
        if (preferDirectory)
        {
            if (Directory.Exists(currentPath)) return currentPath;
            if (Directory.Exists(legacyPath)) return legacyPath;
        }
        else
        {
            if (File.Exists(currentPath)) return currentPath;
            if (File.Exists(legacyPath)) return legacyPath;
        }

        return currentPath;
    }
}
