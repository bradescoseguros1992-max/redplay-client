using System.Net;
using System.Net.Http.Headers;
using RedPlayGamesLauncher.Models;
using SharpCompress.Archives;
using SharpCompress.Common;

namespace RedPlayGamesLauncher.Services;

public sealed class GameInstallerService
{
    public const string CompletePackageUrl =
        "https://github.com/bradescoseguros1992-max/redplay-client/releases/download/v1.0/data.zip";

    private const long MinimumCachedArchiveBytes = 10L * 1024 * 1024;
    private const string PackageCacheFileName = "redplay-client-v1.0-data.zip";
    private static readonly HttpClient Http = CreateHttpClient();
    private readonly IntegrityService _integrity;

    public GameInstallerService(IntegrityService integrity) => _integrity = integrity;

    public async Task InstallOrUpdateAsync(
        string targetDirectory,
        IProgress<InstallProgress> progress,
        CancellationToken cancellationToken,
        string? packageUrl = null,
        string? versionTag = null,
        string? expectedSha256 = null)
    {
        var target = Path.GetFullPath(targetDirectory);
        Directory.CreateDirectory(target);
        var downloadCache = Path.Combine(SettingsStore.RootDirectory, "Downloads");
        var sourceUrl = string.IsNullOrWhiteSpace(packageUrl) ? CompletePackageUrl : packageUrl.Trim();
        if (!RemoteVersionService.IsAllowedReleaseUrl(sourceUrl))
            throw new InvalidDataException("O link do pacote não é um release HTTPS autorizado do GitHub.");
        var cacheFileName = string.IsNullOrWhiteSpace(versionTag)
            ? PackageCacheFileName
            : $"redplay-client-{SanitizeVersionTag(versionTag)}-data.zip";
        var completeArchive = Path.Combine(downloadCache, cacheFileName);

        Directory.CreateDirectory(downloadCache);
        ClearIncompleteDownloadCache(downloadCache);

        string archiveToInstall;
        if (IsUsableCachedArchive(completeArchive, expectedSha256))
        {
            archiveToInstall = completeArchive;
            progress.Report(new InstallProgress(
                "Usando download em cache.",
                1,
                1,
                0,
                IsEntryProgress: true));
        }
        else if (FindCompletedBrowserDownload() is { } browserDownload)
        {
            archiveToInstall = browserDownload;
            progress.Report(new InstallProgress(
                $"Usando download do navegador: {Path.GetFileName(browserDownload)}",
                1,
                1,
                0,
                IsEntryProgress: true));
        }
        else
        {
            await DownloadPackageAsync(
                sourceUrl,
                completeArchive,
                $"Pacote completo GTA San Andreas + SA-MP + SampVoice {versionTag}".Trim(),
                progress,
                cancellationToken,
                expectedSha256);
            archiveToInstall = completeArchive;
        }

        await InstallArchiveIntoClientAsync(
            archiveToInstall,
            target,
            progress,
            cancellationToken);
    }

    public async Task<string> WaitForBrowserDownloadAsync(
        IProgress<InstallProgress> progress,
        CancellationToken cancellationToken)
    {
        var downloadsDirectory = GetWindowsDownloadsDirectory();
        string? previousPath = null;
        long previousSize = -1;
        var stableSamples = 0;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var candidate = FindNewestBrowserDownload(downloadsDirectory);
            if (candidate is not null)
            {
                try
                {
                    var info = new FileInfo(candidate);
                    if (string.Equals(candidate, previousPath, StringComparison.OrdinalIgnoreCase) &&
                        info.Length == previousSize)
                    {
                        stableSamples++;
                    }
                    else
                    {
                        previousPath = candidate;
                        previousSize = info.Length;
                        stableSamples = 0;
                    }

                    if (info.Length > MinimumCachedArchiveBytes &&
                        stableSamples >= 2 &&
                        DateTime.UtcNow - info.LastWriteTimeUtc >= TimeSpan.FromSeconds(3) &&
                        IsReadableArchive(candidate))
                    {
                        return candidate;
                    }
                }
                catch (IOException)
                {
                    stableSamples = 0;
                }
                catch (UnauthorizedAccessException)
                {
                    stableSamples = 0;
                }
            }
            else
            {
                previousPath = null;
                previousSize = -1;
                stableSamples = 0;
            }

            progress.Report(new InstallProgress(
                $"Aguardando o ZIP concluído em {downloadsDirectory}…",
                0,
                null,
                0));
            await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
        }
    }

    public async Task InstallFromBrowserDownloadAsync(
        string archivePath,
        string targetDirectory,
        IProgress<InstallProgress> progress,
        CancellationToken cancellationToken)
    {
        var fullArchivePath = Path.GetFullPath(archivePath);
        if (!IsExpectedBrowserDownload(fullArchivePath) || !IsReadableArchive(fullArchivePath))
            throw new InvalidDataException("O arquivo detectado em Downloads não é um ZIP válido do pacote.");

        var target = Path.GetFullPath(targetDirectory);
        Directory.CreateDirectory(target);
        await InstallArchiveIntoClientAsync(fullArchivePath, target, progress, cancellationToken);
    }

    private async Task InstallArchiveIntoClientAsync(
        string archivePath,
        string target,
        IProgress<InstallProgress> progress,
        CancellationToken cancellationToken)
    {
        progress.Report(new InstallProgress("Extraindo pacote completo…", 0, null, 0));
        await Task.Run(
            () => ExtractPackageArchive(
                archivePath,
                target,
                "pacote completo",
                progress,
                cancellationToken),
            cancellationToken);

        ValidateInstalledGame(target);

        progress.Report(new InstallProgress("Criando referência local de integridade…", 0, null, 0));
        await _integrity.CreateLocalBaselineAsync(target, cancellationToken);
        progress.Report(new InstallProgress("Instalação concluída.", 1, 1, 0));
    }

    private static void ClearIncompleteDownloadCache(string downloadCache)
    {
        foreach (var partialFile in Directory.EnumerateFiles(
                     downloadCache,
                     "*.part",
                     SearchOption.TopDirectoryOnly))
            File.Delete(partialFile);
    }

    private static async Task DownloadPackageAsync(
        string packageUrl,
        string destination,
        string label,
        IProgress<InstallProgress> progress,
        CancellationToken cancellationToken,
        string? expectedSha256 = null)
    {
        if (IsUsableCachedArchive(destination, expectedSha256))
        {
            progress.Report(new InstallProgress(
                $"Usando download em cache: {label}.",
                1,
                1,
                0,
                IsEntryProgress: true));
            return;
        }

        var temporaryPath = destination + $".{Guid.NewGuid():N}.part";
        try
        {
            using var response = await Http.GetAsync(
                packageUrl,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);
            EnsurePackageDownloadSuccess(response);

            var contentType = response.Content.Headers.ContentType?.MediaType ?? "";
            var finalUri = response.RequestMessage?.RequestUri;
            if (finalUri is null || !IsAllowedPackageHost(finalUri.Host))
                throw new InvalidDataException("O download foi redirecionado para um domínio inesperado e foi bloqueado.");
            if (contentType.Contains("html", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("O servidor retornou uma página HTML em vez do arquivo ZIP.");

            var total = response.Content.Headers.ContentLength;
            await using var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            var buffer = new byte[64 * 1024];
            long received = 0;
            var timer = System.Diagnostics.Stopwatch.StartNew();
            await using (var output = new FileStream(
                             temporaryPath,
                             FileMode.CreateNew,
                             FileAccess.Write,
                             FileShare.None,
                             64 * 1024,
                             useAsync: true))
            {
                while (true)
                {
                    var read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                    if (read == 0)
                        break;

                    received += read;
                    if (received > 1_500_000_000)
                        throw new InvalidDataException("O download excedeu o limite de segurança de 1,5 GB.");

                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    var speed = received / Math.Max(timer.Elapsed.TotalSeconds, 0.25);
                    progress.Report(new InstallProgress($"Baixando {label}…", received, total, speed));
                }

                await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            if (received < 1024)
                throw new InvalidDataException($"O download de {label} parece incompleto.");
            if (total is > 0 && received != total.Value)
                throw new InvalidDataException($"O download de {label} terminou incompleto ({received} de {total.Value} bytes).");

            using (var archive = ArchiveFactory.OpenArchive(temporaryPath))
            {
                if (!HasClientExecutablesAtArchiveRoot(archive))
                    throw new InvalidDataException(
                        $"O download de {label} não contém gta_sa.exe e samp.exe na raiz do ZIP.");
            }

            if (!string.IsNullOrWhiteSpace(expectedSha256))
                VerifySha256(temporaryPath, expectedSha256, label);

            File.Move(temporaryPath, destination, overwrite: true);
        }
        finally
        {
            try
            {
                if (File.Exists(temporaryPath))
                    File.Delete(temporaryPath);
            }
            catch
            {
                // Um .part não é usado como cache; a próxima execução o ignorará.
            }
        }
    }

    private static void EnsurePackageDownloadSuccess(HttpResponseMessage response)
    {
        if (response.StatusCode == HttpStatusCode.Forbidden)
        {
            throw new PackageDownloadUnavailableException(
                "O servidor bloqueou o download direto (HTTP 403). Use o botão para abrir o link no navegador; " +
                "o launcher aguardará data.zip em Downloads e continuará automaticamente.");
        }

        response.EnsureSuccessStatusCode();
    }

    private static bool IsAllowedPackageHost(string host) =>
        RemoteVersionService.IsAllowedRedirectHost(host);

    private static bool IsUsableCachedArchive(string archivePath, string? expectedSha256 = null)
    {
        if (!File.Exists(archivePath))
            return false;

        try
        {
            if (new FileInfo(archivePath).Length <= MinimumCachedArchiveBytes)
                throw new InvalidDataException("O arquivo em cache precisa ter mais de 10 MB.");

            using var archive = ArchiveFactory.OpenArchive(archivePath);
            if (HasClientExecutablesAtArchiveRoot(archive) &&
                (string.IsNullOrWhiteSpace(expectedSha256) ||
                 MatchesSha256(archivePath, expectedSha256)))
                return true;
        }
        catch
        {
            // Arquivos incompletos ou inválidos não devem bloquear um novo download.
        }

        try
        {
            File.Delete(archivePath);
        }
        catch
        {
            // O download seguinte exibirá um erro explícito se o cache não puder ser substituído.
        }
        return false;
    }

    private static string SanitizeVersionTag(string value)
    {
        var safe = new string(value.Trim().Where(character =>
            char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or '_').ToArray());
        return safe.Length is > 0 and <= 48 ? safe : "remote";
    }

    private static void VerifySha256(string path, string expectedSha256, string label)
    {
        if (!MatchesSha256(path, expectedSha256))
            throw new InvalidDataException($"O SHA-256 baixado para {label} não corresponde ao informado pelo servidor.");
    }

    private static bool MatchesSha256(string path, string expectedSha256)
    {
        var expected = expectedSha256.Trim().Replace(" ", "", StringComparison.Ordinal);
        if (expected.Length != 64 || expected.Any(character => !Uri.IsHexDigit(character)))
            throw new InvalidDataException("O SHA-256 remoto está em formato inválido.");
        using var stream = File.OpenRead(path);
        var actual = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
        return actual.Equals(expected, StringComparison.OrdinalIgnoreCase);
    }

    private static string GetWindowsDownloadsDirectory() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Downloads");

    private static string? FindCompletedBrowserDownload() =>
        FindNewestBrowserDownload(GetWindowsDownloadsDirectory()) is { } path &&
        IsReadableArchive(path)
            ? path
            : null;

    private static string? FindNewestBrowserDownload(string downloadsDirectory)
    {
        if (!Directory.Exists(downloadsDirectory))
            return null;

        try
        {
            return Directory.EnumerateFiles(
                    downloadsDirectory,
                    "data*.zip",
                    SearchOption.TopDirectoryOnly)
                .Select(path => new FileInfo(path))
                .Where(info => info.Length > MinimumCachedArchiveBytes)
                .OrderByDescending(info => info.LastWriteTimeUtc)
                .Select(info => info.FullName)
                .FirstOrDefault();
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool IsExpectedBrowserDownload(string archivePath)
    {
        var downloads = Path.GetFullPath(GetWindowsDownloadsDirectory())
            .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var fullPath = Path.GetFullPath(archivePath);
        return fullPath.StartsWith(downloads, StringComparison.OrdinalIgnoreCase) &&
               Path.GetFileName(fullPath).StartsWith("data", StringComparison.OrdinalIgnoreCase) &&
               string.Equals(Path.GetExtension(fullPath), ".zip", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsReadableArchive(string archivePath)
    {
        try
        {
            if (!File.Exists(archivePath) ||
                new FileInfo(archivePath).Length <= MinimumCachedArchiveBytes)
                return false;

            using var archive = ArchiveFactory.OpenArchive(archivePath);
            return HasClientExecutablesAtArchiveRoot(archive);
        }
        catch
        {
            return false;
        }
    }

    private static bool HasClientExecutablesAtArchiveRoot(IArchive archive)
    {
        var rootFiles = archive.Entries
            .Where(entry => !entry.IsDirectory)
            .Select(entry => (entry.Key ?? "").Replace('\\', '/').TrimStart('/'))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return rootFiles.Contains("gta_sa.exe") && rootFiles.Contains("samp.exe");
    }

    private static void ExtractPackageArchive(
        string archivePath,
        string destination,
        string label,
        IProgress<InstallProgress> progress,
        CancellationToken cancellationToken)
    {
        using var archive = ArchiveFactory.OpenArchive(archivePath);
        ExtractArchive(archive, destination, label, progress, cancellationToken);
    }

    private static void ExtractArchive(
        IArchive archive,
        string destination,
        string label,
        IProgress<InstallProgress> progress,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(destination);
        var entries = archive.Entries.Where(entry => !entry.IsDirectory).ToArray();
        if (entries.Length == 0)
            throw new InvalidDataException($"O arquivo {label} não contém arquivos para extrair.");

        const int maxEntryCount = 50_000;
        const long maxUncompressedBytes = 15L * 1024 * 1024 * 1024;
        if (entries.Length > maxEntryCount)
            throw new InvalidDataException($"O pacote {label} excede o limite de {maxEntryCount:N0} arquivos.");

        var safeRoot = Path.GetFullPath(destination).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        long totalUncompressed = 0;
        var options = new ExtractionOptions
        {
            ExtractFullPath = true,
            Overwrite = true
        };

        for (var index = 0; index < entries.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entry = entries[index];
            if (entry.Size < 0 || entry.Size > maxUncompressedBytes - totalUncompressed)
                throw new InvalidDataException($"O pacote {label} excede o limite de 15 GB descompactados.");
            totalUncompressed += entry.Size;

            var rawKey = entry.Key ?? "";
            var key = rawKey.Replace('\\', '/').TrimStart('/');
            if (key.Length == 0 || key.Contains(':') || key.Contains('\0') ||
                key.Split('/').Any(part => part == ".."))
                throw new InvalidDataException("O arquivo contém um caminho inválido e foi rejeitado.");

            var outputPath = Path.GetFullPath(Path.Combine(destination, key.Replace('/', Path.DirectorySeparatorChar)));
            if (!outputPath.StartsWith(safeRoot, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("O arquivo tenta gravar fora da pasta de instalação.");

            entry.WriteToDirectory(destination, options);
            progress.Report(new InstallProgress(
                $"Extraindo {label}: {index + 1}/{entries.Length} — {Path.GetFileName(key.Replace('/', Path.DirectorySeparatorChar))}",
                index + 1,
                entries.Length,
                0,
                IsEntryProgress: true));
        }
    }

    private static void ValidateInstalledGame(string target)
    {
        if (!File.Exists(Path.Combine(target, "gta_sa.exe")))
            throw new InvalidDataException("O pacote não instalou gta_sa.exe na pasta selecionada.");
        if (!File.Exists(Path.Combine(target, "samp.exe")))
            throw new InvalidDataException("O pacote não instalou samp.exe na pasta selecionada.");
    }

    private static HttpClient CreateHttpClient()
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(30) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("BrasilPlayRedLauncher", "2.3"));
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("(Windows; Win64; x64)"));
        client.DefaultRequestHeaders.Accept.ParseAdd("application/zip");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/octet-stream");
        client.DefaultRequestHeaders.Accept.ParseAdd("*/*");
        return client;
    }

    public sealed class PackageDownloadUnavailableException(string message) : InvalidOperationException(message)
    {
    }
}
