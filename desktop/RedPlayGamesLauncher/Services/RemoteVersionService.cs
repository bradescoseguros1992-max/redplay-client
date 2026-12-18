using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using RedPlayGamesLauncher.Models;

namespace RedPlayGamesLauncher.Services;

public sealed class RemoteVersionService
{
    private const string VersionJsonUrl =
        "https://raw.githubusercontent.com/bradescoseguros1992-max/redplay-client/main/version_pc.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly HttpClient Http = CreateHttpClient();

    public async Task<RemoteVersionInfo> FetchAsync(CancellationToken cancellationToken)
    {
        var cacheBuster = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"{VersionJsonUrl}?t={cacheBuster}");
        request.Headers.CacheControl = new CacheControlHeaderValue
        {
            NoCache = true,
            NoStore = true,
            MustRevalidate = true
        };
        request.Headers.Pragma.ParseAdd("no-cache");
        request.Headers.Accept.ParseAdd("application/json");

        using var response = await Http.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var finalUri = response.RequestMessage?.RequestUri;
        if (finalUri is null ||
            !finalUri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !finalUri.Host.Equals("raw.githubusercontent.com", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("A consulta de versão foi redirecionada para um host inesperado.");

        var info = await JsonSerializer.DeserializeAsync<RemoteVersionInfo>(
            await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false),
            JsonOptions,
            cancellationToken).ConfigureAwait(false);
        return info ?? throw new InvalidDataException("version_pc.json não contém um objeto válido.");
    }

    public static bool IsAllowedReleaseUrl(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            !uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
            return false;

        return uri.AbsolutePath.StartsWith(
            "/bradescoseguros1992-max/redplay-client/releases/download/",
            StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsAllowedRedirectHost(string host) =>
        host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
        host.Equals("objects.githubusercontent.com", StringComparison.OrdinalIgnoreCase) ||
        host.Equals("release-assets.githubusercontent.com", StringComparison.OrdinalIgnoreCase) ||
        host.Equals("github-releases.githubusercontent.com", StringComparison.OrdinalIgnoreCase);

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli
        })
        {
            Timeout = TimeSpan.FromSeconds(20)
        };
        client.DefaultRequestHeaders.UserAgent.Add(
            new ProductInfoHeaderValue("BrasilPlayRedLauncher", "2.3"));
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return client;
    }
}
