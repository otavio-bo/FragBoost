using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using FragBoost.Core.Updates;

namespace FragBoost.Tests.Core;

/// <summary>Atualização com um servidor HTTP falso: nenhum pedido sai do PC durante os testes.</summary>
public sealed class UpdateCheckerTests : IDisposable
{
    private static readonly byte[] Setup = Encoding.ASCII.GetBytes("instalador de teste");
    private static readonly string SetupHash = Convert.ToHexStringLower(SHA256.HashData(Setup));
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "FragBoost.Tests", "update-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private static string Release(string tag, string? digest = null, bool prerelease = false, bool hashAsset = false) => $$"""
        {
          "tag_name": "{{tag}}",
          "html_url": "https://github.com/dono/fragboost/releases/tag/{{tag}}",
          "draft": false,
          "prerelease": {{(prerelease ? "true" : "false")}},
          "assets": [
            { "name": "FragBoost-Setup-{{tag.TrimStart('v')}}.exe",
              "browser_download_url": "https://github.com/dono/fragboost/releases/download/{{tag}}/FragBoost-Setup.exe"
              {{(digest is null ? "" : $", \"digest\": \"{digest}\"")}} }
            {{(hashAsset ? $", {{ \"name\": \"FragBoost-Setup-{tag.TrimStart('v')}.exe.sha256\", \"browser_download_url\": \"https://github.com/dono/fragboost/releases/download/{tag}/setup.sha256\" }}" : "")}}
          ]
        }
        """;

    [Fact]
    public void Parse_FindsNewerVersion_WithDigest()
    {
        var update = UpdateChecker.Parse(Release("v0.2.0", "sha256:" + SetupHash), new Version(0, 1, 0));
        update.Should().NotBeNull();
        update!.Version.Should().Be(new Version(0, 2, 0));
        update.AssetName.Should().Be("FragBoost-Setup-0.2.0.exe");
        update.Sha256.Should().Be(SetupHash);
    }

    [Theory]
    [InlineData("v0.1.0")]
    [InlineData("v0.0.9")]
    public void Parse_IgnoresSameOrOlderVersions(string tag) =>
        UpdateChecker.Parse(Release(tag), new Version(0, 1, 0, 0)).Should().BeNull();

    [Fact]
    public void Parse_IgnoresPrereleases() =>
        UpdateChecker.Parse(Release("v9.0.0", prerelease: true), new Version(0, 1, 0)).Should().BeNull();

    [Fact]
    public async Task Check_SendsOnlyAGenericRequestToTheConfiguredRepository()
    {
        var handler = new FakeHandler(_ => Json(Release("v0.2.0", "sha256:" + SetupHash)));
        var checker = new UpdateChecker(new HttpClient(handler), "dono/fragboost", new Version(0, 1, 0));

        var update = await checker.CheckAsync();

        update.Should().NotBeNull();
        var request = handler.Requests.Should().ContainSingle().Subject;
        request.RequestUri!.ToString().Should().Be("https://api.github.com/repos/dono/fragboost/releases/latest");
        request.Headers.UserAgent.ToString().Should().Be("FragBoost-Updater/1.0");
    }

    [Fact]
    public async Task Check_RefusesWhenRepositoryIsNotConfigured()
    {
        var checker = new UpdateChecker(new HttpClient(new FakeHandler(_ => throw new InvalidOperationException("não deveria chamar"))), null, new Version(0, 1, 0));
        checker.IsConfigured.Should().BeFalse();
        await checker.Invoking(c => c.CheckAsync()).Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task Download_ChecksTheHash_FromDigest()
    {
        var checker = Checker(_ => Bytes(Setup));
        var update = UpdateChecker.Parse(Release("v0.2.0", "sha256:" + SetupHash), new Version(0, 1, 0))!;

        var path = await checker.DownloadAsync(update, _folder);
        (await File.ReadAllBytesAsync(path)).Should().Equal(Setup);
    }

    [Fact]
    public async Task Download_ChecksTheHash_FromSha256Asset()
    {
        var checker = Checker(r => r.RequestUri!.AbsolutePath.EndsWith(".sha256", StringComparison.Ordinal)
            ? Bytes(Encoding.ASCII.GetBytes(SetupHash + " *FragBoost-Setup-0.2.0.exe\n"))
            : Bytes(Setup));
        var update = UpdateChecker.Parse(Release("v0.2.0", hashAsset: true), new Version(0, 1, 0))!;

        (await checker.DownloadAsync(update, _folder)).Should().EndWith("FragBoost-Setup-0.2.0.exe");
    }

    [Fact]
    public async Task Download_DeletesTheFile_WhenTheHashDoesNotMatch()
    {
        var checker = Checker(_ => Bytes(Encoding.ASCII.GetBytes("arquivo alterado")));
        var update = UpdateChecker.Parse(Release("v0.2.0", "sha256:" + SetupHash), new Version(0, 1, 0))!;

        await checker.Invoking(c => c.DownloadAsync(update, _folder)).Should().ThrowAsync<InvalidDataException>();
        File.Exists(Path.Combine(_folder, update.AssetName)).Should().BeFalse();
    }

    [Fact]
    public async Task Download_Refuses_WhenNoHashWasPublished()
    {
        var checker = Checker(_ => Bytes(Setup));
        var update = UpdateChecker.Parse(Release("v0.2.0"), new Version(0, 1, 0))!;

        await checker.Invoking(c => c.DownloadAsync(update, _folder)).Should().ThrowAsync<InvalidDataException>();
        Directory.Exists(_folder).Should().BeFalse("nada é baixado sem hash");
    }

    private static UpdateChecker Checker(Func<HttpRequestMessage, HttpResponseMessage> respond) =>
        new(new HttpClient(new FakeHandler(respond)), "dono/fragboost", new Version(0, 1, 0));

    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Bytes(byte[] data) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(data) };

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(respond(request));
        }
    }
}
