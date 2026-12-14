using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FragBoost.Windows.Network;

namespace FragBoost.App.ViewModels;

/// <summary>Resultado do teste para um endereço.</summary>
public sealed partial class PingResultViewModel(PingTarget target) : ObservableObject
{
    public PingTarget Target { get; } = target;

    public string Name => Target.Name;

    [ObservableProperty]
    private string _average = "—";

    [ObservableProperty]
    private string _range = "—";

    [ObservableProperty]
    private string _jitter = "—";

    [ObservableProperty]
    private string _loss = "—";

    [ObservableProperty]
    private string _progress = "Aguardando";

    public PingStats? Stats { get; private set; }

    public void Show(PingStats stats)
    {
        Stats = stats;
        var pt = Texts.PtBr;
        Average = stats.AverageMs is { } avg ? string.Create(pt, $"{avg:0} ms") : "sem resposta";
        Range = stats.MinMs is { } min ? string.Create(pt, $"{min} a {stats.MaxMs} ms") : "—";
        Jitter = stats.JitterMs is { } j ? string.Create(pt, $"{j:0.#} ms") : "—";
        Loss = string.Create(pt, $"{stats.LossPercent:0.#}%");
        Progress = "Concluído";
    }
}

/// <summary>Tela Rede: placa de rede, teste de ping/jitter/perda e dicas.</summary>
public sealed partial class NetworkViewModel(NetworkTestService network) : ObservableObject
{
    public const int PingCount = 30;
    private CancellationTokenSource? _cts;
    private AdapterInfo? _adapter;

    public ObservableCollection<PingResultViewModel> Results { get; } = [];

    public ObservableCollection<string> Tips { get; } = [];

    [ObservableProperty]
    private string _adapterTitle = "Procurando a conexão...";

    [ObservableProperty]
    private string _adapterDetails = string.Empty;

    [ObservableProperty]
    private string _customHost = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunTestCommand))]
    private bool _isRunning;

    [ObservableProperty]
    private string? _message;

    public async Task LoadAsync()
    {
        _adapter = await Task.Run(network.GetAdapter);
        if (_adapter is null)
        {
            AdapterTitle = "Sem conexão com a internet";
            AdapterDetails = "Nenhuma placa de rede com acesso à internet foi encontrada.";
            return;
        }

        AdapterTitle = $"{_adapter.KindText}: {_adapter.Description}";
        var parts = new List<string>();
        if (_adapter.LinkSpeedMbps is { } speed)
        {
            parts.Add(speed >= 1000
                ? string.Create(Texts.PtBr, $"Velocidade da conexão: {speed / 1000.0:0.#} Gbps")
                : $"Velocidade da conexão: {speed} Mbps");
        }

        if (_adapter.Wifi is { } wifi)
        {
            if (wifi.SignalPercent is { } signal)
            {
                parts.Add($"Sinal: {signal}%");
            }

            if (wifi.Band is { } band)
            {
                parts.Add($"Faixa: {band}");
            }

            if (wifi.RadioType is { } radio)
            {
                parts.Add($"Padrão: {radio}");
            }

            if (wifi.Channel is { } channel)
            {
                parts.Add(string.Create(CultureInfo.InvariantCulture, $"Canal: {channel}"));
            }
        }

        AdapterDetails = string.Join(" · ", parts);
        if (!IsRunning && Results.Count == 0)
        {
            ResetResults();
        }
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task RunTestAsync()
    {
        _cts = new CancellationTokenSource();
        IsRunning = true;
        Message = null;
        Tips.Clear();
        ResetResults();
        try
        {
            foreach (var row in Results)
            {
                var progress = new Progress<int>(n => row.Progress = $"{n} de {PingCount}");
                try
                {
                    row.Show(await network.RunAsync(row.Target, PingCount, TimeSpan.FromMilliseconds(100), progress, _cts.Token));
                }
                catch (InvalidOperationException ex)
                {
                    row.Progress = ex.Message;
                }
            }

            foreach (var tip in NetworkAdvisor.Tips(_adapter, Results.Where(r => r.Stats is not null).Select(r => (r.Target, r.Stats!)).ToList()))
            {
                Tips.Add(tip);
            }
        }
        catch (OperationCanceledException)
        {
            Message = "Teste cancelado.";
        }
        finally
        {
            IsRunning = false;
            _cts.Dispose();
            _cts = null;
        }
    }

    [RelayCommand]
    private void Cancel() => _cts?.Cancel();

    private bool CanRun() => !IsRunning;

    private void ResetResults()
    {
        Results.Clear();
        foreach (var target in network.DefaultTargets())
        {
            Results.Add(new PingResultViewModel(target));
        }

        if (!string.IsNullOrWhiteSpace(CustomHost))
        {
            Results.Add(new PingResultViewModel(new PingTarget(CustomHost.Trim(), CustomHost.Trim())));
        }
    }
}
