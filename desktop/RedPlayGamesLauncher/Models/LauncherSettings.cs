namespace RedPlayGamesLauncher.Models;

public sealed class LauncherSettings
{
    public const string OfficialInstagramUrl = "https://www.instagram.com/redplay_game?jplx=aXp2empvdHJlbm9n";
    public const string OfficialWhatsAppUrl = "https://whatsapp.com/channel/0029ValVZOG4dTnIzdrUlc3f";
    public const string OfficialKwaiUrl = "https://k.kwai.com/u/@redplaygamesofc/N1CrlELa";
    public const string OfficialFacebookUrl = "https://www.facebook.com/profile.php?id=61596865924636";
    public const string OfficialTikTokUrl = "https://www.tiktok.com/@redplay9151?_r=1&_t=ZS-9BjhdFKDLEa";
    public const string OfficialYouTubeUrl = "https://youtube.com/@redplaygames-l7w?si=brXmux6xbCNxhc88";

    public string Nickname { get; set; } = "";
    public bool LegalDocumentsAccepted { get; set; }
    public string GameDirectory { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "BrasilPlayRed",
        "Client");
    public string DiscordUrl { get; set; } = "";
    public string InstagramUrl { get; set; } = OfficialInstagramUrl;
    public string WhatsAppUrl { get; set; } = OfficialWhatsAppUrl;
    public string KwaiUrl { get; set; } = OfficialKwaiUrl;
    public string FacebookUrl { get; set; } = OfficialFacebookUrl;
    public string TikTokUrl { get; set; } = OfficialTikTokUrl;
    public string YouTubeUrl { get; set; } = OfficialYouTubeUrl;
    public string WebsiteUrl { get; set; } = "";
    public string DeveloperUrl { get; set; } = "";
    public string RadialMenuKey { get; set; } = "Z";
    public string InstalledDataVersion { get; set; } = "1.0.0";
    public string LastRemoteNoticeHash { get; set; } = "";
    public int? SocialLinksVersion { get; set; }
    public List<HotkeyBind> Binds { get; set; } =
    [
        new() { Key = "F2", Command = "/ligar" },
        new() { Key = "F3", Command = "/trancar" },
        new() { Key = "F4", Command = "/portamalas" }
    ];
}

public sealed class HotkeyBind
{
    public string Key { get; set; } = "F2";
    public string Command { get; set; } = "/ligar";
}

public sealed record ServerStatus(bool Online, int Players, int MaxPlayers, int PingMs, string Message)
{
    public static ServerStatus Offline(string message) => new(false, 0, 0, -1, message);
}

public sealed record ScanFinding(
    string RelativePath,
    string Category,
    string Message,
    bool CanQuarantine,
    bool IsIntegrityMismatch = false);

public sealed record InstallProgress(
    string Phase,
    long BytesReceived,
    long? TotalBytes,
    double BytesPerSecond,
    bool IsEntryProgress = false)
{
    public double Percent => TotalBytes is > 0
        ? Math.Clamp(BytesReceived * 100d / TotalBytes.Value, 0, 100)
        : 0;
}
