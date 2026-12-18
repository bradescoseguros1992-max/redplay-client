using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RedPlayGamesLauncher.Services;

public static class SampVoiceConfigService
{
    private static readonly string[] CandidateFileNames =
    [
        "sv_config.json",
        "svconfig.json",
        "sampvoice.json",
        "sampvoice.ini",
        "sv_config.ini",
        "svconfig.ini"
    ];
    private const uint SupportedBinaryConfigVersion = 0x01000000;
    private const int BinarySettingsPacketLength = 24;
    private const int BinaryTailPacketLength = 20;

    private enum BinaryConfigResult
    {
        Unchanged,
        Updated,
        Unsupported
    }

    private enum ConfigSetting
    {
        MicrophoneEnabled,
        MicrophoneVolume,
        PushToTalkKey,
        RecordingDevice
    }

    public static string Configure(string gameDirectory)
    {
        var candidates = new List<string>();
        var configDirectories = new[]
        {
            gameDirectory,
            Path.Combine(gameDirectory, "SAMP"),
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "GTA San Andreas User Files",
                "sampvoice")
        };
        foreach (var directory in configDirectories)
        {
            if (!Directory.Exists(directory))
                continue;

            foreach (var name in CandidateFileNames)
            {
                var path = Path.Combine(directory, name);
                if (File.Exists(path) && !candidates.Contains(path, StringComparer.OrdinalIgnoreCase))
                    candidates.Add(path);
            }
        }

        var binaryCandidates = configDirectories
            .Select(directory => Path.Combine(directory, "svconfig.bin"))
            .Where(File.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (candidates.Count == 0 && binaryCandidates.Length == 0)
        {
            return "Nenhuma configuração SampVoice reconhecida foi encontrada. O botão B pode ser controlado pelo servidor.";
        }

        var updated = 0;
        var failures = 0;
        foreach (var path in candidates)
        {
            try
            {
                var changed = Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase)
                    ? ConfigureJson(path)
                    : ConfigureIni(path);
                if (changed)
                    updated++;
            }
            catch
            {
                failures++;
            }
        }

        foreach (var path in binaryCandidates)
        {
            try
            {
                var result = ConfigureBinary(path);
                if (result == BinaryConfigResult.Updated)
                    updated++;
                else if (result == BinaryConfigResult.Unsupported)
                    failures++;
            }
            catch
            {
                failures++;
            }
        }

        var summary = updated > 0
            ? $"SampVoice: atualizei {updated} arquivo(s) para microfone ativo, volume 100 e dispositivo padrão; também solicitei PTT B (66) nos arquivos de texto que aceitam essa opção."
            : failures > 0
                ? "SampVoice: encontrei configurações, mas não consegui reconhecer todas com segurança; os arquivos desconhecidos foram preservados."
                : "SampVoice: as configurações de microfone já estavam corretas nos arquivos reconhecidos.";
        if (failures > 0)
            summary += $" Não consegui editar {failures} arquivo(s); verifique permissões/formato.";
        summary += " Se o servidor enviar a tecla PTT, configure B também no servidor.";
        return summary;
    }

    private static BinaryConfigResult ConfigureBinary(string path)
    {
        var data = File.ReadAllBytes(path);
        if (data.Length < 4 + 1 + BinarySettingsPacketLength + 1 + BinaryTailPacketLength ||
            BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0, 4)) != SupportedBinaryConfigVersion)
            return BinaryConfigResult.Unsupported;

        var languageEnd = Array.IndexOf(data, (byte)'\n', 4);
        if (languageEnd < 4 || languageEnd - 4 >= 64)
            return BinaryConfigResult.Unsupported;

        var packetStart = languageEnd + 1;
        var deviceStart = packetStart + BinarySettingsPacketLength;
        if (deviceStart >= data.Length)
            return BinaryConfigResult.Unsupported;

        var deviceEnd = Array.IndexOf(data, (byte)'\n', deviceStart);
        var deviceContentEnd = deviceEnd > deviceStart && data[deviceEnd - 1] == '\r'
            ? deviceEnd - 1
            : deviceEnd;
        if (deviceEnd < deviceStart ||
            deviceContentEnd - deviceStart >= 512 ||
            data.AsSpan(4, languageEnd - 4).Contains((byte)0) ||
            data.AsSpan(deviceStart, deviceContentEnd - deviceStart).Contains((byte)0) ||
            data.Length - (deviceEnd + 1) != BinaryTailPacketLength)
            return BinaryConfigResult.Unsupported;

        // SampVoice 1.0.0 serializes the microphone flag and volume in this
        // little-endian packet; an empty device name selects Windows' default.
        var rebuilt = new byte[packetStart + BinarySettingsPacketLength + 1 + BinaryTailPacketLength];
        Buffer.BlockCopy(data, 0, rebuilt, 0, packetStart + BinarySettingsPacketLength);
        rebuilt[packetStart + 19] = 1;
        BinaryPrimitives.WriteInt32LittleEndian(rebuilt.AsSpan(packetStart + 20, 4), 100);
        rebuilt[packetStart + BinarySettingsPacketLength] = (byte)'\n';
        Buffer.BlockCopy(
            data,
            deviceEnd + 1,
            rebuilt,
            packetStart + BinarySettingsPacketLength + 1,
            BinaryTailPacketLength);

        if (data.AsSpan().SequenceEqual(rebuilt))
            return BinaryConfigResult.Unchanged;

        var backupPath = path + ".launcher.bak";
        if (!File.Exists(backupPath))
            File.Copy(path, backupPath);

        WriteAtomically(path, rebuilt);
        return BinaryConfigResult.Updated;
    }

    private static bool ConfigureJson(string path)
    {
        var root = JsonNode.Parse(File.ReadAllText(path)) as JsonObject
                   ?? throw new InvalidDataException("O arquivo JSON não contém um objeto.");
        var found = new HashSet<ConfigSetting>();
        var changed = UpdateJsonObject(root, found);

        changed |= AddMissingJsonSetting(root, found, ConfigSetting.MicrophoneEnabled, "micro_enable");
        changed |= AddMissingJsonSetting(root, found, ConfigSetting.MicrophoneVolume, "micro_volume");
        changed |= AddMissingJsonSetting(root, found, ConfigSetting.PushToTalkKey, "push_to_talk_key");
        changed |= AddMissingJsonSetting(root, found, ConfigSetting.RecordingDevice, "micro_device");

        if (changed)
            WriteAtomically(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        return changed;
    }

    private static bool UpdateJsonObject(JsonObject value, HashSet<ConfigSetting> found)
    {
        var changed = false;
        foreach (var key in value.Select(pair => pair.Key).ToArray())
        {
            var setting = GetSetting(key);
            if (setting is not null)
            {
                var replacement = CreateJsonValue(setting.Value);
                found.Add(setting.Value);
                if (value[key]?.ToJsonString() != replacement?.ToJsonString())
                {
                    value[key] = replacement;
                    changed = true;
                }
                continue;
            }

            changed |= value[key] switch
            {
                JsonObject child => UpdateJsonObject(child, found),
                JsonArray array => UpdateJsonArray(array, found),
                _ => false
            };
        }

        return changed;
    }

    private static bool UpdateJsonArray(JsonArray values, HashSet<ConfigSetting> found)
    {
        var changed = false;
        foreach (var value in values)
        {
            changed |= value switch
            {
                JsonObject child => UpdateJsonObject(child, found),
                JsonArray array => UpdateJsonArray(array, found),
                _ => false
            };
        }
        return changed;
    }

    private static bool AddMissingJsonSetting(
        JsonObject root,
        HashSet<ConfigSetting> found,
        ConfigSetting setting,
        string key)
    {
        if (found.Contains(setting))
            return false;

        root[key] = CreateJsonValue(setting);
        found.Add(setting);
        return true;
    }

    private static JsonNode CreateJsonValue(ConfigSetting setting) => setting switch
    {
        ConfigSetting.MicrophoneEnabled => JsonValue.Create(true)!,
        ConfigSetting.MicrophoneVolume => JsonValue.Create(100)!,
        ConfigSetting.PushToTalkKey => JsonValue.Create(66)!,
        ConfigSetting.RecordingDevice => JsonValue.Create("")!,
        _ => throw new ArgumentOutOfRangeException(nameof(setting))
    };

    private static bool ConfigureIni(string path)
    {
        var lines = File.ReadAllLines(path).ToList();
        var found = new HashSet<ConfigSetting>();
        var changed = false;

        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index];
            var trimmed = line.TrimStart();
            if (trimmed.Length == 0 || trimmed.StartsWith(';') || trimmed.StartsWith('#') ||
                trimmed.StartsWith('['))
                continue;

            var separator = line.IndexOf('=');
            if (separator < 0)
                continue;

            var setting = GetSetting(line[..separator].Trim());
            if (setting is null)
                continue;

            var desired = GetIniValue(setting.Value);
            found.Add(setting.Value);
            if (!string.Equals(line[(separator + 1)..].Trim(), desired, StringComparison.OrdinalIgnoreCase))
            {
                lines[index] = line[..(separator + 1)] + desired;
                changed = true;
            }
        }

        changed |= AddMissingIniSetting(lines, found, ConfigSetting.MicrophoneEnabled, "micro_enable");
        changed |= AddMissingIniSetting(lines, found, ConfigSetting.MicrophoneVolume, "micro_volume");
        changed |= AddMissingIniSetting(lines, found, ConfigSetting.PushToTalkKey, "push_to_talk_key");
        changed |= AddMissingIniSetting(lines, found, ConfigSetting.RecordingDevice, "micro_device");

        if (changed)
            WriteAtomically(path, string.Join(Environment.NewLine, lines) + Environment.NewLine);
        return changed;
    }

    private static bool AddMissingIniSetting(
        List<string> lines,
        HashSet<ConfigSetting> found,
        ConfigSetting setting,
        string key)
    {
        if (found.Contains(setting))
            return false;

        lines.Add($"{key}={GetIniValue(setting)}");
        found.Add(setting);
        return true;
    }

    private static string GetIniValue(ConfigSetting setting) => setting switch
    {
        ConfigSetting.MicrophoneEnabled => "1",
        ConfigSetting.MicrophoneVolume => "100",
        ConfigSetting.PushToTalkKey => "66",
        ConfigSetting.RecordingDevice => "",
        _ => throw new ArgumentOutOfRangeException(nameof(setting))
    };

    private static ConfigSetting? GetSetting(string key)
    {
        var normalized = new string(key.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        return normalized switch
        {
            "microenable" or "microphoneenable" or "micenable" or "capturemicrophone" =>
                ConfigSetting.MicrophoneEnabled,
            "microvolume" or "microphonevolume" or "micvolume" or "recordingvolume" =>
                ConfigSetting.MicrophoneVolume,
            "pttkey" or "pushtotalkkey" or "microkey" or "microphonekey" =>
                ConfigSetting.PushToTalkKey,
            "microdevice" or "microphonedevice" or "recordingdevice" or "inputdevice" =>
                ConfigSetting.RecordingDevice,
            _ => null
        };
    }

    private static void WriteAtomically(string path, string contents)
    {
        var temporaryPath = path + ".launcher.tmp";
        File.WriteAllText(temporaryPath, contents, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(temporaryPath, path, overwrite: true);
    }

    private static void WriteAtomically(string path, byte[] contents)
    {
        var temporaryPath = path + ".launcher.tmp";
        File.WriteAllBytes(temporaryPath, contents);
        File.Move(temporaryPath, path, overwrite: true);
    }
}
