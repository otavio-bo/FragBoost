using System.Net;
using FluentAssertions;
using FragBoost.Tests.Fakes;
using FragBoost.Windows.Network;

namespace FragBoost.Tests.Windows;

/// <summary>Teste de rede com pings simulados: nenhum pacote sai do PC durante os testes.</summary>
public sealed class NetworkTests
{
    private static AdapterInfo Cable(long speed = 1000, string description = "Realtek PCIe GbE Family Controller") =>
        new("Ethernet", description, ConnectionKind.Cabo, speed, IPAddress.Parse("192.168.0.1"), null);

    [Fact]
    public void Stats_ComputeAverageJitterAndLoss()
    {
        var stats = PingStatsCalculator.Compute([10, 12, null, 10, 16]);
        stats.Sent.Should().Be(5);
        stats.Received.Should().Be(4);
        stats.LossPercent.Should().Be(20);
        stats.AverageMs.Should().Be(12);
        stats.MinMs.Should().Be(10);
        stats.MaxMs.Should().Be(16);
        stats.JitterMs.Should().BeApproximately((2 + 2 + 6) / 3.0, 0.001, "média da diferença entre respostas seguidas");
    }

    [Fact]
    public void Stats_WithNoReplies_HaveFullLoss()
    {
        var stats = PingStatsCalculator.Compute([null, null]);
        stats.LossPercent.Should().Be(100);
        stats.AverageMs.Should().BeNull();
        stats.JitterMs.Should().BeNull();
    }

    [Fact]
    public async Task Service_PingsTheRouterAndPublicServers()
    {
        var pinger = new FakePinger(20, 22);
        var service = new NetworkTestService(pinger, new FakeNetworkAdapterInfo(Cable()));
        var targets = service.DefaultTargets();
        targets.Select(t => t.Host).Should().Equal("192.168.0.1", "1.1.1.1", "8.8.8.8");

        var progress = new List<int>();
        var stats = await service.RunAsync(targets[1], 4, TimeSpan.Zero, new SyncProgress(progress), CancellationToken.None);
        stats.Received.Should().Be(4);
        stats.AverageMs.Should().Be(21);
        pinger.Targets.Should().OnlyContain(a => a.Equals(IPAddress.Parse("1.1.1.1")));
        progress.Should().Equal(1, 2, 3, 4);
    }

    [Fact]
    public void Tips_RecommendCable_On24GhzWifiWithWeakSignal()
    {
        var wifi = new AdapterInfo("Wi-Fi", "Intel Wi-Fi 6 AX201", ConnectionKind.WiFi, 300, IPAddress.Parse("192.168.0.1"),
            new WifiDetails(45, "2,4 GHz", "802.11n", 6));
        var tips = NetworkAdvisor.Tips(wifi, []);
        tips.Should().Contain(t => t.Contains("cabo de rede"));
        tips.Should().Contain(t => t.Contains("2,4 GHz"));
        tips.Should().Contain(t => t.Contains("45%"));
    }

    [Fact]
    public void Tips_Flag_GigabitCardRunningAt100Mbps()
    {
        NetworkAdvisor.Tips(Cable(100), []).Should().Contain(t => t.Contains("1 Gbps") && t.Contains("100 Mbps"));
        NetworkAdvisor.Tips(Cable(1000), []).Should().ContainSingle().Which.Should().Contain("boa");
    }

    [Fact]
    public void Tips_PointToHomeNetwork_WhenTheRouterLosesPackets()
    {
        var router = new PingTarget("Seu roteador", "192.168.0.1");
        var tips = NetworkAdvisor.Tips(Cable(), [(router, PingStatsCalculator.Compute([1, null, 30, 2, 1]))]);
        tips.Should().Contain(t => t.Contains("perda") && t.Contains("rede de casa"));
        tips.Should().Contain(t => t.Contains("oscila"));
    }

    [Theory]
    [InlineData("""
            Nome                   : Wi-Fi
            Estado                 : conectado
            SSID                   : MinhaRede
            Tipo de rádio          : 802.11ax
            Banda                  : 5 GHz
            Canal                  : 36
            Sinal                  : 82%
        """, 82, "5 GHz", "802.11ax", 36)]
    [InlineData("""
            Name                   : Wi-Fi
            State                  : connected
            SSID                   : MyNetwork
            Radio type             : 802.11n
            Channel                : 11
            Signal                 : 54%
        """, 54, "2,4 GHz", "802.11n", 11)]
    public void WifiParser_ReadsPortugueseAndEnglish(string output, int signal, string band, string radio, int channel)
    {
        var wifi = WifiParser.Parse(output);
        wifi.Should().Be(new WifiDetails(signal, band, radio, channel));
    }

    [Fact]
    public void WifiParser_ReturnsNull_WhenWifiServiceIsOff() =>
        WifiParser.Parse("O Serviço de Configuração Automática sem Fio (wlansvc) não está em execução.").Should().BeNull();

    private sealed class SyncProgress(List<int> values) : IProgress<int>
    {
        public void Report(int value) => values.Add(value);
    }
}
