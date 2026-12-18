using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RedPlayGamesLauncher.Models;

public sealed class RemoteVersionInfo
{
    [JsonPropertyName("versao_codigo")]
    public JsonElement LauncherVersionCodeValue { get; set; }

    [JsonPropertyName("aviso_ativo")]
    public JsonElement NoticeActiveValue { get; set; }

    [JsonPropertyName("aviso_titulo")]
    public string NoticeTitle { get; set; } = "";

    [JsonPropertyName("aviso_mensagem")]
    public string NoticeMessage { get; set; } = "";

    [JsonPropertyName("aviso_id")]
    public string NoticeId { get; set; } = "";

    [JsonPropertyName("data_versao")]
    public JsonElement DataVersionValue { get; set; }

    [JsonPropertyName("data_link")]
    public string DataLink { get; set; } = "";

    [JsonPropertyName("link_exe")]
    public string LauncherLink { get; set; } = "";

    [JsonPropertyName("sha256_exe")]
    public string LauncherSha256 { get; set; } = "";

    [JsonPropertyName("sha256_data")]
    public string DataSha256 { get; set; } = "";

    public int LauncherVersionCode => ReadInt(LauncherVersionCodeValue);

    public string DataVersion => ReadScalar(DataVersionValue);

    public bool NoticeActive => NoticeActiveValue.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.String => bool.TryParse(NoticeActiveValue.GetString(), out var active) && active,
        JsonValueKind.Number => NoticeActiveValue.TryGetInt32(out var numeric) && numeric != 0,
        _ => false
    };

    public string GetNoticeIdentity()
    {
        if (!string.IsNullOrWhiteSpace(NoticeId))
            return NoticeId.Trim();

        var content = $"{NoticeTitle.Trim()}\n{NoticeMessage.Trim()}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
    }

    private static int ReadInt(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
            return number;
        if (value.ValueKind == JsonValueKind.String &&
            int.TryParse(value.GetString(), out number))
            return number;
        return 0;
    }

    private static string ReadScalar(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString() ?? "",
        JsonValueKind.Number => value.ToString(),
        _ => ""
    };
}
