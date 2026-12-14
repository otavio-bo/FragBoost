using System.Collections.ObjectModel;
using System.Globalization;
using System.Media;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FragBoost.App.Services;
using FragBoost.Telemetry;

namespace FragBoost.App.ViewModels;

/// <summary>Uma gravação na lista.</summary>
public sealed class BenchmarkSessionItem(BenchmarkSession session)
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public BenchmarkSession Session { get; } = session;

    public string Title => string.Create(PtBr, $"{Session.Label} · {Session.CreatedAt.ToLocalTime():dd/MM/yyyy HH:mm}");

    public string Summary
    {
        get
        {
            var s = Session.Stats;
            return string.Create(
                PtBr,
                $"{s.AverageFps:0} FPS médio · 1% low {s.Low1Fps:0} · 0,1% low {s.Low01Fps:0} · 99% dos quadros em até {s.FrametimeP99Ms:0.0} ms · variação {s.FrametimeStdDevMs:0.00} ms · {s.DurationSeconds:0} s");
        }
    }
}

public sealed record ComparisonRow(string Name, string Before, string After, string Delta, bool Improved, bool Worsened);

/// <summary>Tela Benchmark: gravar, lista de sessões, gráfico de frametime e comparação A/B.</summary>
public sealed partial class BenchmarkViewModel : ObservableObject
{
    public const string HotkeyText = "Ctrl+Shift+F9";

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    private readonly BenchmarkService _benchmark;
    private readonly IDialogService _dialogs;
    private readonly IMonitorWindowService _monitor;
    private CancellationTokenSource? _recordingCancel;

    public BenchmarkViewModel(BenchmarkService benchmark, IDialogService dialogs, IMonitorWindowService monitor)
    {
        _benchmark = benchmark;
        _dialogs = dialogs;
        _monitor = monitor;
        _monitor.SessionSaved += (_, session) => OnUi(async () =>
        {
            Info = session is null
                ? "Monitor fechado. O CS2 quase não rodou, então nenhum relatório foi salvo."
                : $"Relatório da sessão de jogo salvo: {new BenchmarkSessionItem(session).Summary}.";
            await LoadAsync();
        });
    }

    public IReadOnlyList<string> LabelSuggestions { get; } = ["Antes", "Depois"];

    public IReadOnlyList<int> Durations { get; } = [60, 90, 120];

    public IReadOnlyList<int> Delays { get; } = [0, 5, 10];

    public ObservableCollection<BenchmarkSessionItem> Sessions { get; } = [];

    public ObservableCollection<string> Labels { get; } = [];

    public ObservableCollection<ComparisonRow> ComparisonRows { get; } = [];

    public string Hotkey => HotkeyText;

    [ObservableProperty]
    private string? _unavailableReason;

    [ObservableProperty]
    private string _label = "Antes";

    [ObservableProperty]
    private int _selectedDuration = 60;

    [ObservableProperty]
    private int _selectedDelay = 5;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    private bool _isRecording;

    [ObservableProperty]
    private double _progressValue;

    [ObservableProperty]
    private string? _progressText;

    [ObservableProperty]
    private string? _message;

    [ObservableProperty]
    private string? _info;

    [ObservableProperty]
    private string? _beforeLabel;

    [ObservableProperty]
    private string? _afterLabel;

    [ObservableProperty]
    private string? _comparisonSummary;

    [ObservableProperty]
    private string? _comparisonWarning;

    [ObservableProperty]
    private bool _hasComparison;

    [ObservableProperty]
    private string? _chartTitle;

    [ObservableProperty]
    private IReadOnlyList<double>? _chartFrametimes;

    public bool IsIdle => !IsRecording;

    public async Task LoadAsync()
    {
        UnavailableReason = _benchmark.UnavailableReason;
        var sessions = await _benchmark.GetSessionsAsync();
        Sessions.Clear();
        foreach (var session in sessions)
        {
            Sessions.Add(new BenchmarkSessionItem(session));
        }

        var labels = sessions.Select(s => s.Label).Distinct().Order(StringComparer.CurrentCulture).ToList();
        var before = BeforeLabel;
        var after = AfterLabel;
        Labels.Clear();
        foreach (var label in labels)
        {
            Labels.Add(label);
        }

        BeforeLabel = labels.Contains(before ?? string.Empty) ? before : labels.FirstOrDefault(l => l == "Antes") ?? labels.FirstOrDefault();
        AfterLabel = labels.Contains(after ?? string.Empty) ? after : labels.FirstOrDefault(l => l == "Depois") ?? labels.FirstOrDefault(l => l != BeforeLabel);
        UpdateComparison();

        if (ChartTitle is null && Sessions.FirstOrDefault() is { } latest)
        {
            ShowChart(latest);
        }
    }

    partial void OnBeforeLabelChanged(string? value) => UpdateComparison();

    partial void OnAfterLabelChanged(string? value) => UpdateComparison();

    private void UpdateComparison()
    {
        ComparisonRows.Clear();
        HasComparison = false;
        ComparisonSummary = null;
        ComparisonWarning = null;
        if (BeforeLabel is null || AfterLabel is null || BeforeLabel == AfterLabel)
        {
            return;
        }

        var sessions = Sessions.Select(i => i.Session).ToList();
        if (!sessions.Any(s => s.Label == BeforeLabel) || !sessions.Any(s => s.Label == AfterLabel))
        {
            return;
        }

        var comparison = BenchmarkService.Compare(sessions, BeforeLabel, AfterLabel);
        foreach (var metric in comparison.Metrics)
        {
            var format = metric.Unit == "ms" ? "0.00" : "0";
            ComparisonRows.Add(new ComparisonRow(
                metric.Name,
                $"{metric.Before.ToString(format, PtBr)} {metric.Unit}",
                $"{metric.After.ToString(format, PtBr)} {metric.Unit}",
                metric.DeltaText,
                metric.Improved,
                metric.Worsened));
        }

        ComparisonSummary = $"{comparison.Summary} (mediana de {comparison.RunsBefore} × {comparison.RunsAfter} gravações)";
        ComparisonWarning = comparison.Warning;
        HasComparison = true;
    }

    [RelayCommand]
    private Task RecordAsync() => StartRecordingAsync(SelectedDelay, fromHotkey: false);

    /// <summary>Atalho global: grava sem contagem e avisa com sons no começo e no fim (o jogo está em tela cheia).</summary>
    public Task RecordFromHotkeyAsync() => IsRecording ? Task.CompletedTask : StartRecordingAsync(0, fromHotkey: true);

    private async Task StartRecordingAsync(int delay, bool fromHotkey)
    {
        Message = null;
        Info = null;
        if (UnavailableReason is { } reason)
        {
            Message = reason;
            return;
        }

        IsRecording = true;
        ProgressValue = 0;
        _recordingCancel = new CancellationTokenSource();
        var progress = new Progress<RecordingProgress>(p =>
        {
            ProgressValue = p.CountingDown ? 0 : 100.0 * p.SecondsElapsed / p.SecondsTotal;
            ProgressText = p.CountingDown
                ? $"Começando em {p.SecondsElapsed} s… volte para o jogo."
                : $"Gravando… {p.SecondsElapsed} de {p.SecondsTotal} s. Jogue normalmente até terminar.";
        });

        try
        {
            if (fromHotkey)
            {
                SystemSounds.Asterisk.Play();
            }

            var session = await _benchmark.RecordAsync(Label, SelectedDuration, delay, progress, _recordingCancel.Token);
            Info = $"Gravação \"{session.Label}\" salva: {new BenchmarkSessionItem(session).Summary}.";
            ChartTitle = null;
            await LoadAsync();
        }
        catch (OperationCanceledException)
        {
            Info = "Gravação cancelada. Nada foi salvo.";
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or TimeoutException)
        {
            Message = ex.Message;
        }
        finally
        {
            if (fromHotkey)
            {
                SystemSounds.Exclamation.Play();
            }

            IsRecording = false;
            ProgressText = null;
            _recordingCancel.Dispose();
            _recordingCancel = null;
        }
    }

    [RelayCommand]
    private void CancelRecording() => _recordingCancel?.Cancel();

    [RelayCommand]
    private void ShowChart(BenchmarkSessionItem item)
    {
        var frames = _benchmark.LoadFrametimes(item.Session);
        if (frames.Count == 0)
        {
            ChartTitle = $"{item.Title}: o arquivo da gravação não existe mais.";
            ChartFrametimes = null;
            return;
        }

        ChartTitle = $"Frametime de {item.Title} (picos = travadas)";
        ChartFrametimes = frames;
    }

    [RelayCommand]
    private async Task DeleteAsync(BenchmarkSessionItem item)
    {
        if (!await _dialogs.ConfirmAsync("Excluir gravação", $"Excluir a gravação \"{item.Title}\"? Isso não pode ser desfeito.", "Excluir"))
        {
            return;
        }

        await _benchmark.DeleteAsync(item.Session);
        ChartTitle = null;
        ChartFrametimes = null;
        await LoadAsync();
    }

    [RelayCommand]
    private void OpenMonitor() => _monitor.Show();

    private static void OnUi(Func<Task> action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            _ = action();
        }
        else
        {
            dispatcher.BeginInvoke(action);
        }
    }
}
