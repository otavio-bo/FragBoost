using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace FragBoost.Core.Updates;

/// <summary>Versão nova publicada nas releases do GitHub do projeto.</summary>
public sealed record UpdateInfo(Version Version, string PageUrl, string AssetName, string DownloadUrl, string? Sha256, string? HashAssetUrl);

/// <summary>
/// Procura atualização nas releases do GitHub do projeto. Só roda quando o usuário liga a opção ou clica em
/// "Procurar agora" (é a única consulta de rede do app fora o teste de ping). Não envia nenhum dado do usuário:
/// é um pedido público à API do GitHub, com um User-Agent genérico.
/// </summary>
public sealed class UpdateChecker(HttpClient http, string? repository, Version currentVersion)
{
    public const string SetupPrefix = "FragBoost-Setup-";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(repository) && repository.Count(c => c == '/') == 1;

    public string? Repository => repository;

    /// <summary>A versão nova, ou null se esta já é a mais recente.</summary>
    public async Task<UpdateInfo?> CheckAsync(CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
        {
            throw new InvalidOperationException("Esta versão do FragBoost não tem um endereço de atualização configurado.");
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri($"https://api.github.com/repos/{repository}/releases/latest"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("FragBoost-Updater", "1.0"));
        using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null; // nenhuma release publicada ainda
        }

        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return Parse(json, currentVersion);
    }

    /// <summary>Baixa o instalador e confere o SHA-256. Sem hash publicado, recusa.</summary>
    public async Task<string> DownloadAsync(UpdateInfo update, string folder, CancellationToken cancellationToken = default)
    {
        var expected = update.Sha256;
        if (expected is null && update.HashAssetUrl is { } hashUrl)
        {
            var text = await http.GetStringAsync(new Uri(hashUrl), cancellationToken).ConfigureAwait(false);
            expected = text.Split([' ', '\t', '\r', '\n', '*'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        }

        if (expected is null || expected.Length != 64)
        {
            throw new InvalidDataException("A atualização não publicou o hash SHA-256 do instalador. Por segurança ela não será baixada.");
        }

        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, update.AssetName);
        await using (var source = await http.GetStreamAsync(new Uri(update.DownloadUrl), cancellationToken).ConfigureAwait(false))
        await using (var target = File.Create(path))
        {
            await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
        }

        string actual;
        await using (var stream = File.OpenRead(path))
        {
            actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
        }

        if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(path);
            throw new InvalidDataException("O instalador baixado não confere com o hash publicado. Ele foi apagado.");
        }

        return path;
    }

    public static UpdateInfo? Parse(string json, Version current)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.TryGetProperty("draft", out var draft) && draft.GetBoolean()
            || root.TryGetProperty("prerelease", out var pre) && pre.GetBoolean())
        {
            return null;
        }

        var tag = root.GetProperty("tag_name").GetString() ?? string.Empty;
        if (!Version.TryParse(tag.TrimStart('v', 'V'), out var version) || Normalize(version) <= Normalize(current))
        {
            return null;
        }

        var assets = root.GetProperty("assets").EnumerateArray().ToList();
        var setup = assets.FirstOrDefault(a => a.GetProperty("name").GetString() is { } n
                                                && n.StartsWith(SetupPrefix, StringComparison.OrdinalIgnoreCase)
                                                && n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
        if (setup.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var name = setup.GetProperty("name").GetString()!;
        string? sha = setup.TryGetProperty("digest", out var digest) && digest.GetString() is { } d && d.StartsWith("sha256:", StringComparison.Ordinal)
            ? d["sha256:".Length..]
            : null;
        var hashAsset = assets.FirstOrDefault(a => string.Equals(a.GetProperty("name").GetString(), name + ".sha256", StringComparison.OrdinalIgnoreCase));
        return new UpdateInfo(
            version,
            root.GetProperty("html_url").GetString() ?? string.Empty,
            name,
            setup.GetProperty("browser_download_url").GetString()!,
            sha,
            hashAsset.ValueKind == JsonValueKind.Object ? hashAsset.GetProperty("browser_download_url").GetString() : null);
    }

    private static Version Normalize(Version v) =>
        new(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));

    public static string FormatVersion(Version v) => string.Create(CultureInfo.InvariantCulture, $"{v.Major}.{v.Minor}.{Math.Max(v.Build, 0)}");
}
