using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FragBoost.App.Services;
using FragBoost.App.Views.Pages;
using FragBoost.Core.Diagnostics;
using FragBoost.Core.Engine;
using FragBoost.Core.Storage;
using FragBoost.Windows.Security;

namespace FragBoost.App.ViewModels;

/// <summary>Painel: nota do PC, estado do app e o botão "Otimizar". Nada é aplicado ao abrir o app.</summary>
public sealed partial class DashboardViewModel : ObservableObject
{
    private readonly ConfigService _config;
    private readonly DiagnosticsViewModel _diagnostics;
    private readonly IAppNavigator _navigator;

    public DashboardViewModel(
        TweakEngine engine,
        AppPaths paths,
        ConfigService config,
        DiagnosticsViewModel diagnostics,
        IAppNavigator navigator)
    {
        _config = config;
        _diagnostics = diagnostics;
        _navigator = navigator;

        IsAdministrator = ElevationInfo.IsAdministrator();
        AdminStatus = IsAdministrator
            ? "Rodando como administrador"
            : "Sem privilégio de administrador: os ajustes não poderão ser aplicados";
        DataDirectory = paths.DataDirectory;
        TweakCount = engine.Tweaks.Count;

        diagnostics.ReportUpdated += (_, report) => ShowScore(report.Score, report.CreatedAt);
    }

    public bool IsAdministrator { get; }

    public string AdminStatus { get; }

    public string DataDirectory { get; }

    public int TweakCount { get; }

    public string TweakCountText => TweakCount == 1 ? "1 ajuste no catálogo" : $"{TweakCount} ajustes no catálogo";

    [ObservableProperty]
    private string _score = "—";

    [ObservableProperty]
    private string _scoreHint = "Ainda não analisado";

    [ObservableProperty]
    private string _bottleneck = "—";

    [ObservableProperty]
    private string _lastFps = "—";

    [ObservableProperty]
    private string _lastLow1 = "—";

    public async Task LoadAsync()
    {
        var score = await _config.GetIntAsync(ConfigKeys.LastScore);
        var when = await _config.GetAsync(ConfigKeys.LastScanAt);
        if (score is not null && DateTimeOffset.TryParse(when, Texts.PtBr, System.Globalization.DateTimeStyles.RoundtripKind, out var at))
        {
            ShowScore(score.Value, at);
        }
    }

    /// <summary>Fluxo principal: Analisar → Revisar → Aplicar → Medir. Começa pela análise.</summary>
    [RelayCommand]
    private async Task OptimizeAsync()
    {
        _navigator.Navigate(typeof(DiagnosticsPage));
        await _diagnostics.AnalyzeAsync();
    }

    private void ShowScore(int score, DateTimeOffset at)
    {
        Score = score.ToString(Texts.PtBr);
        ScoreHint = $"Análise de {Texts.Date(at)}";
    }
}
