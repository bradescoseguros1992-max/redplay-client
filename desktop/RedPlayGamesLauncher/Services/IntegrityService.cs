using System.Security.Cryptography;
using System.Text.Json;
using RedPlayGamesLauncher.Models;

namespace RedPlayGamesLauncher.Services;

public sealed class IntegrityService
{
    private static readonly HashSet<string> SuspiciousDirectories =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "cleo", "moonloader", "sampfuncs", "reshade-shaders"
        };

    private static readonly HashSet<string> SuspiciousExtensions =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ".cs", ".lua", ".luac", ".sf"
        };

    private static readonly string[] CriticalFileNames =
    [
        "gta_sa.exe", "samp.dll", "handling.cfg", "weapon.dat", "ped.ifp",
        "sampvoice.dll", "sampvoice.asi"
    ];
    private static readonly HashSet<string> MutableVoiceConfigurationNames =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "sampvoice.ini", "sv_config.json", "svconfig.json", "sampvoice.json",
            "sv_config.ini", "svconfig.ini", "svconfig.bin"
        };
    private static readonly string[] RequiredCoreFileNames =
    [
        "gta_sa.exe", "samp.dll", "handling.cfg", "weapon.dat", "ped.ifp"
    ];

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public async Task CreateLocalBaselineAsync(string gameDirectory, CancellationToken cancellationToken)
    {
        var files = FindCriticalFiles(gameDirectory);
        var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            hashes[Path.GetRelativePath(gameDirectory, file)] = await HashFileAsync(file, cancellationToken);
        }

        Directory.CreateDirectory(SettingsStore.RootDirectory);
        var baseline = new IntegrityBaseline
        {
            CreatedAtUtc = DateTimeOffset.UtcNow,
            GameDirectory = Path.GetFullPath(gameDirectory),
            Files = hashes
        };
        await File.WriteAllTextAsync(
            SettingsStore.ManifestPath,
            JsonSerializer.Serialize(baseline, JsonOptions),
            cancellationToken);
    }

    public async Task<IReadOnlyList<ScanFinding>> ScanAsync(
        string gameDirectory,
        CancellationToken cancellationToken)
    {
        var root = Path.GetFullPath(gameDirectory);
        if (!Directory.Exists(root))
            return [new ScanFinding("", "Instalação", "A pasta do jogo não existe.", false)];

        var findings = new List<ScanFinding>();
        var baseline = await LoadBaselineAsync(cancellationToken);
        var foundFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (baseline is null)
        {
            findings.Add(new ScanFinding(
                "",
                "Integridade",
                "Ainda não existe uma referência local de hashes. A validação oficial exige hashes publicados pelo servidor.",
                false));
        }

        foreach (var path in EnumerateSafePaths(root, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var relative = Path.GetRelativePath(root, path);
            if (Directory.Exists(path))
            {
                if (SuspiciousDirectories.Contains(Path.GetFileName(path)))
                    findings.Add(new ScanFinding(relative, "Pasta incompatível", "Pasta não permitida pelo perfil do servidor.", true));
                continue;
            }

            var extension = Path.GetExtension(path);
            foundFileNames.Add(Path.GetFileName(path));
            if (SuspiciousExtensions.Contains(extension))
            {
                findings.Add(new ScanFinding(relative, "Arquivo incompatível", $"Extensão {extension} requer revisão.", true));
                continue;
            }

            var fileName = Path.GetFileName(path);
            if ((fileName.Equals("d3d9.dll", StringComparison.OrdinalIgnoreCase) ||
                 fileName.Equals("dxgi.dll", StringComparison.OrdinalIgnoreCase)) &&
                (baseline is null || !baseline.Files.ContainsKey(relative)))
            {
                findings.Add(new ScanFinding(relative, "DLL não verificada", "O arquivo não tem hash conhecido no manifesto local.", true));
            }
        }

        foreach (var requiredName in RequiredCoreFileNames)
        {
            if (!foundFileNames.Contains(requiredName))
            {
                findings.Add(new ScanFinding(
                    requiredName,
                    "Arquivo crítico ausente",
                    $"O arquivo obrigatório {requiredName} não foi encontrado.",
                    false,
                    true));
            }
        }

        if (baseline is not null)
        {
            foreach (var (relativePath, expectedHash) in baseline.Files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (MutableVoiceConfigurationNames.Contains(Path.GetFileName(relativePath)))
                    continue;
                var fullPath = GetContainedPath(root, relativePath);
                if (!File.Exists(fullPath))
                {
                    if (RequiredCoreFileNames.Contains(Path.GetFileName(relativePath), StringComparer.OrdinalIgnoreCase) &&
                        !foundFileNames.Contains(Path.GetFileName(relativePath)))
                        continue;
                    findings.Add(new ScanFinding(relativePath, "Arquivo crítico ausente", "O arquivo registrado no manifesto não foi encontrado.", false, true));
                    continue;
                }

                var actualHash = await HashFileAsync(fullPath, cancellationToken);
                if (!CryptographicOperations.FixedTimeEquals(
                        Convert.FromHexString(expectedHash),
                        Convert.FromHexString(actualHash)))
                {
                    findings.Add(new ScanFinding(relativePath, "Hash alterado", "O arquivo difere da referência local criada após a instalação.", false, true));
                }
            }
        }

        return findings;
    }

    public async Task<string> QuarantineAsync(
        string gameDirectory,
        IEnumerable<ScanFinding> selectedFindings,
        CancellationToken cancellationToken)
    {
        var root = Path.GetFullPath(gameDirectory);
        var batchDirectory = Path.Combine(SettingsStore.QuarantineDirectory, DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        Directory.CreateDirectory(batchDirectory);

        var moved = new List<QuarantineEntry>();
        foreach (var finding in selectedFindings.Where(f => f.CanQuarantine))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var source = GetContainedPath(root, finding.RelativePath);
            if (!File.Exists(source) && !Directory.Exists(source))
                continue;

            var destination = GetContainedPath(batchDirectory, finding.RelativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            if (File.Exists(source))
                File.Move(source, destination);
            else
                Directory.Move(source, destination);

            moved.Add(new QuarantineEntry(finding.RelativePath, Path.GetRelativePath(SettingsStore.QuarantineDirectory, destination)));
        }

        await File.WriteAllTextAsync(
            Path.Combine(batchDirectory, "quarantine-manifest.json"),
            JsonSerializer.Serialize(moved, JsonOptions),
            cancellationToken);
        return batchDirectory;
    }

    public async Task<int> RestoreLatestQuarantineAsync(string gameDirectory, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(SettingsStore.QuarantineDirectory))
            return 0;

        var batch = Directory.EnumerateDirectories(SettingsStore.QuarantineDirectory)
            .OrderByDescending(Directory.GetLastWriteTimeUtc)
            .FirstOrDefault();
        if (batch is null)
            return 0;

        var manifestPath = Path.Combine(batch, "quarantine-manifest.json");
        if (!File.Exists(manifestPath))
            return 0;

        var entries = JsonSerializer.Deserialize<List<QuarantineEntry>>(
            await File.ReadAllTextAsync(manifestPath, cancellationToken)) ?? [];
        var restored = 0;
        var root = Path.GetFullPath(gameDirectory);
        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var source = GetContainedPath(SettingsStore.QuarantineDirectory, entry.QuarantineRelativePath);
            var destination = GetContainedPath(root, entry.GameRelativePath);
            if ((!File.Exists(source) && !Directory.Exists(source)) ||
                File.Exists(destination) || Directory.Exists(destination))
                continue;

            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            if (File.Exists(source))
                File.Move(source, destination);
            else
                Directory.Move(source, destination);
            restored++;
        }

        return restored;
    }

    private static async Task<IntegrityBaseline?> LoadBaselineAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(SettingsStore.ManifestPath))
            return null;
        try
        {
            var json = await File.ReadAllTextAsync(SettingsStore.ManifestPath, cancellationToken);
            return JsonSerializer.Deserialize<IntegrityBaseline>(json);
        }
        catch
        {
            return null;
        }
    }

    private static IEnumerable<string> FindCriticalFiles(string root) =>
        EnumerateSafePaths(root, CancellationToken.None)
            .Where(path => File.Exists(path) &&
                           CriticalFileNames.Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase));

    private static IEnumerable<string> EnumerateSafePaths(string root, CancellationToken cancellationToken)
    {
        var quarantinePath = Path.GetFullPath(SettingsStore.QuarantineDirectory)
            .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var stack = new Stack<(string Path, int Depth)>();
        stack.Push((root, 0));
        while (stack.TryPop(out var current))
        {
            cancellationToken.ThrowIfCancellationRequested();
            IEnumerable<string> entries;
            try
            {
                entries = Directory.EnumerateFileSystemEntries(current.Path).ToArray();
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }
            catch (IOException)
            {
                continue;
            }

            foreach (var entry in entries)
            {
                FileAttributes attributes;
                try { attributes = File.GetAttributes(entry); }
                catch { continue; }

                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    continue;
                if ((attributes & FileAttributes.Directory) != 0 &&
                    (Path.GetFullPath(entry) + Path.DirectorySeparatorChar)
                        .StartsWith(quarantinePath, StringComparison.OrdinalIgnoreCase))
                    continue;

                yield return entry;
                if ((attributes & FileAttributes.Directory) != 0 && current.Depth < 10)
                    stack.Push((entry, current.Depth + 1));
            }
        }
    }

    private static string GetContainedPath(string root, string relativePath)
    {
        var fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var fullPath = Path.GetFullPath(Path.Combine(fullRoot, relativePath));
        if (!fullPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Caminho fora da pasta permitida.");
        return fullPath;
    }

    private static async Task<string> HashFileAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, useAsync: true);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexString(hash);
    }

    private sealed class IntegrityBaseline
    {
        public DateTimeOffset CreatedAtUtc { get; set; }
        public string GameDirectory { get; set; } = "";
        public Dictionary<string, string> Files { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed record QuarantineEntry(string GameRelativePath, string QuarantineRelativePath);
}
