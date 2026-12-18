using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace RedPlayGamesLauncher.Services;

internal static class LauncherUpdateService
{
    private const string LegacyLauncherFileName = "RedPlayGamesLauncher.exe";
    private const string CurrentLauncherFileName = "BrasilPlayRedLauncher.exe";
    private const string DefaultLauncherUpdateUrl =
        "https://github.com/bradescoseguros1992-max/redplay-client/releases/download/pc-launcher-v2.3/BrasilPlayRedLauncher.exe";
    private const long MaxLauncherBytes = 500L * 1024 * 1024;
    private static readonly HttpClient Http = CreateHttpClient();

    public static string GetUpdateUrl(string configuredUrl) =>
        string.IsNullOrWhiteSpace(configuredUrl) ? DefaultLauncherUpdateUrl : configuredUrl.Trim();

    public static async Task<string> DownloadUpdateAsync(
        string configuredUrl,
        string expectedSha256,
        CancellationToken cancellationToken)
    {
        var url = GetUpdateUrl(configuredUrl);
        if (!RemoteVersionService.IsAllowedReleaseUrl(url))
            throw new InvalidDataException("O link de atualização do launcher não pertence ao release oficial autorizado.");

        var updateDirectory = Path.Combine(SettingsStore.RootDirectory, "Updates");
        Directory.CreateDirectory(updateDirectory);
        var temporaryPath = Path.Combine(updateDirectory, $"launcher-{Guid.NewGuid():N}.part");
        var stagedPath = Path.Combine(updateDirectory, $"launcher-{Guid.NewGuid():N}.exe");

        try
        {
            using var response = await Http.GetAsync(
                url,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            var finalUri = response.RequestMessage?.RequestUri;
            if (finalUri is null || !RemoteVersionService.IsAllowedRedirectHost(finalUri.Host))
                throw new InvalidDataException("O download de atualização foi redirecionado para um host não autorizado.");
            var contentLength = response.Content.Headers.ContentLength;
            if (contentLength is > MaxLauncherBytes)
                throw new InvalidDataException("O executável de atualização excede o limite de 500 MB.");

            await using var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using (var output = new FileStream(
                             temporaryPath,
                             FileMode.CreateNew,
                             FileAccess.Write,
                             FileShare.None,
                             64 * 1024,
                             useAsync: true))
            {
                var buffer = new byte[64 * 1024];
                long total = 0;
                while (true)
                {
                    var count = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                    if (count == 0)
                        break;
                    total += count;
                    if (total > MaxLauncherBytes)
                        throw new InvalidDataException("O executável de atualização excede o limite de 500 MB.");
                    await output.WriteAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
                }
                await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            if (new FileInfo(temporaryPath).Length < 5 * 1024 * 1024)
                throw new InvalidDataException("O arquivo recebido é pequeno demais para ser o launcher.");

            await using (var stream = File.OpenRead(temporaryPath))
            {
                var signature = new byte[2];
                if (await stream.ReadAsync(signature, cancellationToken).ConfigureAwait(false) != 2 ||
                    signature[0] != (byte)'M' || signature[1] != (byte)'Z')
                    throw new InvalidDataException("O arquivo de atualização não é um executável PE do Windows.");
            }

            if (!string.IsNullOrWhiteSpace(expectedSha256))
            {
                var expected = expectedSha256.Trim();
                if (expected.Length != 64 || expected.Any(character => !Uri.IsHexDigit(character)))
                    throw new InvalidDataException("O SHA-256 do executável está em formato inválido.");
                await using var stream = File.OpenRead(temporaryPath);
                var actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
                if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("O SHA-256 do executável baixado não corresponde ao informado.");
            }

            File.Move(temporaryPath, stagedPath, overwrite: true);
            return stagedPath;
        }
        finally
        {
            TryDelete(temporaryPath);
        }
    }

    public static void StartApplyHelper(string stagedPath)
    {
        var currentExecutable = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(currentExecutable))
            throw new InvalidOperationException("Não foi possível localizar o executável atual.");

        var updateDirectory = Path.Combine(SettingsStore.RootDirectory, "Updates");
        Directory.CreateDirectory(updateDirectory);
        var helperExecutable = Path.Combine(updateDirectory, $"launcher-update-helper-{Guid.NewGuid():N}.exe");
        File.Copy(currentExecutable, helperExecutable, overwrite: false);

        var start = new ProcessStartInfo(helperExecutable)
        {
            UseShellExecute = false,
            CreateNoWindow = true
        };
        start.ArgumentList.Add("--apply-update");
        start.ArgumentList.Add(Path.GetFullPath(stagedPath));
        start.ArgumentList.Add(Environment.ProcessId.ToString());
        start.ArgumentList.Add(Path.GetFullPath(currentExecutable));
        _ = Process.Start(start) ?? throw new InvalidOperationException("Não foi possível iniciar o atualizador.");
    }

    public static bool ApplyUpdateFromArguments(string[] args)
    {
        if (args.Length != 4 || !args[0].Equals("--apply-update", StringComparison.OrdinalIgnoreCase))
            return false;

        try
        {
            if (!OperatingSystem.IsWindows() ||
                !int.TryParse(args[2], out var parentProcessId))
                throw new InvalidOperationException("Parâmetros do atualizador inválidos.");

            var updateRoot = Path.GetFullPath(Path.Combine(SettingsStore.RootDirectory, "Updates"))
                .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var staged = Path.GetFullPath(args[1]);
            var target = Path.GetFullPath(args[3]);
            var helper = Environment.ProcessPath
                ?? throw new InvalidOperationException("Não foi possível localizar o atualizador temporário.");
            if (!staged.StartsWith(updateRoot, StringComparison.OrdinalIgnoreCase) ||
                !File.Exists(staged) ||
                !Path.GetExtension(staged).Equals(".exe", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("O executável temporário não está na pasta de atualização autorizada.");
            var targetFileName = Path.GetFileName(target);
            if ((!targetFileName.Equals(LegacyLauncherFileName, StringComparison.OrdinalIgnoreCase) &&
                 !targetFileName.Equals(CurrentLauncherFileName, StringComparison.OrdinalIgnoreCase)) ||
                Path.GetFullPath(helper).Equals(target, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("O destino da atualização não é o launcher oficial.");
            var destinationDirectory = Path.GetDirectoryName(target)
                ?? throw new InvalidDataException("A pasta de destino da atualização é inválida.");
            var destination = Path.Combine(destinationDirectory, CurrentLauncherFileName);

            try
            {
                using var parent = Process.GetProcessById(parentProcessId);
                if (!parent.WaitForExit(90_000))
                    throw new TimeoutException("O launcher anterior não fechou dentro do prazo de atualização.");
            }
            catch (ArgumentException)
            {
                // O processo principal já terminou.
            }

            var replacement = destination + ".new";
            Exception? lastError = null;
            for (var attempt = 0; attempt < 12; attempt++)
            {
                try
                {
                    File.Copy(staged, replacement, overwrite: true);
                    File.Move(replacement, destination, overwrite: true);
                    DeleteLegacyLauncher(destinationDirectory, destination);
                    var start = new ProcessStartInfo(destination)
                    {
                        UseShellExecute = true,
                        WorkingDirectory = destinationDirectory
                    };
                    Process.Start(start);
                    TryDelete(staged);
                    _ = MoveFileExW(helper, null, 0x00000004);
                    return true;
                }
                catch (IOException exception)
                {
                    lastError = exception;
                    Thread.Sleep(1000);
                }
            }

            throw new IOException("Não foi possível substituir o launcher após várias tentativas.", lastError);
        }
        catch (Exception exception)
        {
            Program.ReportFatal(exception);
            return true;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Arquivo temporário pode ser removido manualmente após uma atualização interrompida.
        }
    }

    private static void DeleteLegacyLauncher(string destinationDirectory, string currentExecutable)
    {
        var legacyPath = Path.Combine(destinationDirectory, LegacyLauncherFileName);
        if (legacyPath.Equals(currentExecutable, StringComparison.OrdinalIgnoreCase))
            return;

        try
        {
            if (File.Exists(legacyPath))
                File.Delete(legacyPath);
        }
        catch (Exception exception)
        {
            Program.ReportRecoverable("Não foi possível remover o executável antigo do launcher", exception);
        }
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli
        })
        {
            Timeout = TimeSpan.FromMinutes(20)
        };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("BrasilPlayRedLauncher", "2.3"));
        client.DefaultRequestHeaders.Accept.ParseAdd("application/octet-stream");
        client.DefaultRequestHeaders.Accept.ParseAdd("*/*");
        return client;
    }

    [System.Runtime.InteropServices.DllImport(
        "kernel32.dll",
        CharSet = System.Runtime.InteropServices.CharSet.Unicode,
        SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool MoveFileExW(string existingFileName, string? newFileName, uint flags);
}
