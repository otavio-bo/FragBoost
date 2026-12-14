using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace FragBoost.Windows.Network;

public enum ConnectionKind
{
    Cabo,
    WiFi,
    Outro,
}

/// <summary>Dados do Wi-Fi conectado (sem o nome da rede).</summary>
public sealed record WifiDetails(int? SignalPercent, string? Band, string? RadioType, int? Channel);

/// <summary>A placa de rede que leva à internet.</summary>
public sealed record AdapterInfo(
    string Name,
    string Description,
    ConnectionKind Kind,
    long? LinkSpeedMbps,
    IPAddress? Gateway,
    WifiDetails? Wifi)
{
    public string KindText => Kind switch
    {
        ConnectionKind.Cabo => "Cabo (Ethernet)",
        ConnectionKind.WiFi => "Wi-Fi",
        _ => "Outro",
    };

    /// <summary>A placa suporta 1 Gbps ou mais (pelo nome do modelo).</summary>
    public bool IsGigabitCapable =>
        new[] { "GbE", "Gigabit", "2.5G", "2.5 G", "5G Ethernet", "10G" }.Any(w => Description.Contains(w, StringComparison.OrdinalIgnoreCase));
}

public interface INetworkAdapterInfo
{
    /// <summary>A placa com gateway (a que leva à internet), ou null sem conexão.</summary>
    AdapterInfo? GetActive();
}

public interface IPinger
{
    /// <summary>Tempo de resposta em ms, ou null se o pacote se perdeu.</summary>
    Task<long?> PingAsync(IPAddress address, TimeSpan timeout, CancellationToken cancellationToken);
}

public sealed record PingTarget(string Name, string Host);

/// <param name="JitterMs">Média da diferença entre pings seguidos: quanto o ping "oscila".</param>
public sealed record PingStats(int Sent, int Received, double? AverageMs, long? MinMs, long? MaxMs, double? JitterMs)
{
    public double LossPercent => Sent == 0 ? 0 : 100.0 * (Sent - Received) / Sent;
}

public static class PingStatsCalculator
{
    public static PingStats Compute(IReadOnlyList<long?> results)
    {
        var ok = results.Where(r => r is not null).Select(r => r!.Value).ToList();
        if (ok.Count == 0)
        {
            return new PingStats(results.Count, 0, null, null, null, null);
        }

        double? jitter = ok.Count < 2 ? null : ok.Zip(ok.Skip(1), (a, b) => Math.Abs(b - a)).Average();
        return new PingStats(results.Count, ok.Count, ok.Average(), ok.Min(), ok.Max(), jitter);
    }
}

/// <summary>
/// Teste de ping, jitter e perda. Envia só pings (pacotes ICMP pequenos) para os endereços da lista;
/// nenhum dado do usuário sai do PC.
/// </summary>
public sealed class NetworkTestService(IPinger pinger, INetworkAdapterInfo adapters)
{
    public static readonly PingTarget Cloudflare = new("Cloudflare (1.1.1.1)", "1.1.1.1");
    public static readonly PingTarget Google = new("Google (8.8.8.8)", "8.8.8.8");

    public AdapterInfo? GetAdapter() => adapters.GetActive();

    /// <summary>Seu roteador (mede a rede de casa) e dois servidores públicos (medem a internet).</summary>
    public IReadOnlyList<PingTarget> DefaultTargets()
    {
        var list = new List<PingTarget>();
        if (adapters.GetActive()?.Gateway is { } gateway)
        {
            list.Add(new PingTarget("Seu roteador", gateway.ToString()));
        }

        list.Add(Cloudflare);
        list.Add(Google);
        return list;
    }

    public async Task<PingStats> RunAsync(
        PingTarget target,
        int count,
        TimeSpan interval,
        IProgress<int>? progress,
        CancellationToken cancellationToken)
    {
        var address = await ResolveAsync(target.Host, cancellationToken).ConfigureAwait(false);
        var results = new List<long?>(count);
        for (var i = 0; i < count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            results.Add(await pinger.PingAsync(address, TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false));
            progress?.Report(i + 1);
            if (i < count - 1 && interval > TimeSpan.Zero)
            {
                await Task.Delay(interval, cancellationToken).ConfigureAwait(false);
            }
        }

        return PingStatsCalculator.Compute(results);
    }

    private static async Task<IPAddress> ResolveAsync(string host, CancellationToken cancellationToken)
    {
        if (IPAddress.TryParse(host.Trim(), out var ip))
        {
            return ip;
        }

        try
        {
            var addresses = await Dns.GetHostAddressesAsync(host.Trim(), cancellationToken).ConfigureAwait(false);
            return addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? addresses.First();
        }
        catch (Exception ex) when (ex is SocketException or InvalidOperationException or ArgumentException)
        {
            throw new InvalidOperationException($"Não foi possível encontrar o endereço \"{host}\".", ex);
        }
    }
}

/// <summary>Dicas em linguagem simples a partir do adaptador e dos resultados.</summary>
public static class NetworkAdvisor
{
    public static IReadOnlyList<string> Tips(AdapterInfo? adapter, IReadOnlyList<(PingTarget Target, PingStats Stats)> results)
    {
        var tips = new List<string>();
        if (adapter is null)
        {
            tips.Add("Nenhuma conexão com a internet foi encontrada.");
            return tips;
        }

        if (adapter.Kind == ConnectionKind.WiFi)
        {
            tips.Add("Você está no Wi-Fi. Um cabo de rede deixa o ping mais estável e evita perda de pacotes; é a melhoria de rede que mais faz diferença.");
            if (adapter.Wifi?.Band is { } band && band.StartsWith("2", StringComparison.Ordinal))
            {
                tips.Add("O Wi-Fi está na faixa de 2,4 GHz, que tem mais interferência. Se o roteador tiver 5 GHz, conecte nela.");
            }

            if (adapter.Wifi?.SignalPercent is < 60)
            {
                tips.Add($"O sinal do Wi-Fi está fraco ({adapter.Wifi.SignalPercent}%). Aproxime o PC do roteador ou use cabo.");
            }
        }

        if (adapter.Kind == ConnectionKind.Cabo && adapter.LinkSpeedMbps is <= 100)
        {
            tips.Add(adapter.IsGigabitCapable
                ? $"Sua placa de rede é de 1 Gbps, mas está conectada a {adapter.LinkSpeedMbps} Mbps. Normalmente é cabo velho ou danificado (use Cat5e ou melhor) ou uma porta de 100 Mbps no roteador. Para jogar o ping importa mais que a velocidade, mas o cabo ruim também pode perder pacotes."
                : $"O cabo está conectado a {adapter.LinkSpeedMbps} Mbps. Se o seu plano de internet for maior que isso, verifique o cabo e a porta do roteador.");
        }

        foreach (var (target, stats) in results)
        {
            var local = target.Name == "Seu roteador";
            if (stats.Received == 0)
            {
                tips.Add($"{target.Name} não respondeu. {(local ? "Alguns roteadores bloqueiam ping." : "A rede pode estar bloqueando ping (ICMP).")}");
                continue;
            }

            if (stats.LossPercent >= 1)
            {
                tips.Add(string.Create(CultureInfo.GetCultureInfo("pt-BR"),
                    $"{stats.LossPercent:0.#}% de perda de pacotes para {target.Name}. {(local ? "O problema está na sua rede de casa (Wi-Fi, cabo ou roteador)." : "Se o roteador não perde pacotes, o problema pode ser da operadora.")}"));
            }

            if (local && stats.AverageMs > 5)
            {
                tips.Add(string.Create(CultureInfo.GetCultureInfo("pt-BR"),
                    $"O ping até o seu roteador está em {stats.AverageMs:0} ms (o normal no cabo é 1 a 2 ms). Algo na rede de casa está atrasando: Wi-Fi, roteador sobrecarregado ou alguém baixando muito."));
            }

            if (stats.JitterMs > 5)
            {
                tips.Add(string.Create(CultureInfo.GetCultureInfo("pt-BR"),
                    $"O ping para {target.Name} oscila {stats.JitterMs:0.#} ms entre um pacote e outro. No jogo isso aparece como engasgos; downloads e streaming na mesma rede pioram."));
            }
        }

        if (tips.Count == 0)
        {
            tips.Add("Sua conexão está boa: ping estável e sem perda de pacotes.");
        }

        return tips;
    }
}

public sealed class SystemPinger : IPinger
{
    public async Task<long?> PingAsync(IPAddress address, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var ping = new Ping();
        try
        {
            var reply = await ping.SendPingAsync(address, timeout, cancellationToken: cancellationToken).ConfigureAwait(false);
            return reply.Status == IPStatus.Success ? reply.RoundtripTime : null;
        }
        catch (PingException)
        {
            return null;
        }
    }
}

/// <summary>Lê a placa ativa pelo .NET e, no Wi-Fi, o sinal e a faixa pelo "netsh wlan show interfaces" (só leitura).</summary>
public sealed class WindowsNetworkAdapterInfo : INetworkAdapterInfo
{
    static WindowsNetworkAdapterInfo()
    {
        // A saída do netsh usa a página de código do console (850 no Windows em português).
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public AdapterInfo? GetActive()
    {
        var adapter = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up
                        && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
            .Select(n => (Nic: n, Gateway: n.GetIPProperties().GatewayAddresses
                .Select(g => g.Address)
                .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any))))
            .FirstOrDefault(x => x.Gateway is not null);
        if (adapter.Nic is null)
        {
            return null;
        }

        var kind = adapter.Nic.NetworkInterfaceType switch
        {
            NetworkInterfaceType.Wireless80211 => ConnectionKind.WiFi,
            NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT => ConnectionKind.Cabo,
            _ => ConnectionKind.Outro,
        };
        long? speed = adapter.Nic.Speed > 0 ? adapter.Nic.Speed / 1_000_000 : null;
        return new AdapterInfo(adapter.Nic.Name, adapter.Nic.Description, kind, speed, adapter.Gateway,
            kind == ConnectionKind.WiFi ? WifiParser.Parse(RunNetsh()) : null);
    }

    private static string RunNetsh()
    {
        try
        {
            var info = new ProcessStartInfo("netsh", "wlan show interfaces")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                StandardOutputEncoding = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage),
            };
            using var process = Process.Start(info);
            if (process is null)
            {
                return string.Empty;
            }

            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit(5000);
            return output;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException)
        {
            return string.Empty;
        }
    }
}

/// <summary>Lê a saída do "netsh wlan show interfaces" em português ou inglês. Não guarda o nome da rede.</summary>
public static class WifiParser
{
    public static WifiDetails? Parse(string output)
    {
        int? signal = null;
        int? channel = null;
        string? band = null;
        string? radio = null;
        foreach (var line in output.Split('\n'))
        {
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0)
            {
                continue;
            }

            var label = line[..colon].Trim();
            var value = line[(colon + 1)..].Trim();
            if (Is(label, "Sinal", "Signal"))
            {
                signal = int.TryParse(value.TrimEnd('%').Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) ? s : null;
            }
            else if (Is(label, "Banda", "Band"))
            {
                band = value;
            }
            else if (Is(label, "Canal", "Channel"))
            {
                channel = int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var c) ? c : null;
            }
            else if (label.StartsWith("Tipo de r", StringComparison.OrdinalIgnoreCase) || Is(label, "Radio type"))
            {
                radio = value;
            }
        }

        if (signal is null && channel is null && band is null)
        {
            return null;
        }

        // Versões antigas do Windows não mostram a faixa: deduz pelo canal.
        band ??= channel switch
        {
            null => null,
            <= 14 => "2,4 GHz",
            _ => "5 GHz",
        };
        return new WifiDetails(signal, band, radio, channel);
    }

    private static bool Is(string label, params string[] names) =>
        names.Any(n => string.Equals(label, n, StringComparison.OrdinalIgnoreCase));
}
