using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FragBoost.App.Services;
using FragBoost.Core.Diagnostics;
using FragBoost.Core.Engine;
using FragBoost.Core.Storage;
using Wpf.Ui.Controls;

namespace FragBoost.App.ViewModels;

public sealed record FactLine(string Label, string Value);

public sealed partial class IssueViewModel(DiagnosticIssue issue) : ObservableObject
{
    public DiagnosticIssue Issue { get; } = issue;

    public string Title => Issue.Title;

    public string Explanation => Issue.Explanation;

    public string SeverityText => Texts.Severity(Issue.Severity);

    public ControlAppearance SeverityAppearance => Issue.Severity switch
    {
        IssueSeverity.Critico => ControlAppearance.Danger,
        IssueSeverity.Importante => ControlAppearance.Caution,
        IssueSeverity.Aviso => ControlAppearance.Info,
        _ => ControlAppearance.Secondary,
    };

    public bool HasFix => Issue.FixTweakId is not null;

    public bool HasLink => Issue.LinkUrl is not null;

    public string LinkText => Issue.LinkText ?? "Abrir site oficial";

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string? _message;
}

/// <summary>Tela Diagnóstico: varredura, nota de 0 a 100 e problemas com "Corrigir".</summary>
public sealed partial class DiagnosticsViewModel(
    ISystemScanner scanner,
    TweakEngine engine,
    ConfigService config) : ObservableObject
{
    /// <summary>Avisa o Painel quando sai uma nota nova.</summary>
    public event EventHandler<DiagnosticReport>? ReportUpdated;

    public ObservableCollection<IssueViewModel> Issues { get; } = [];

    public ObservableCollection<FactLine> Facts { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAnalyze))]
    private bool _isScanning;

    [ObservableProperty]
    private bool _hasReport;

    [ObservableProperty]
    private int _score;

    [ObservableProperty]
    private string _summary = "Clique em \"Analisar\" para verificar o PC. Nada é alterado durante a análise.";

    [ObservableProperty]
    private string? _errors;

    [ObservableProperty]
    private string? _fixMessage;

    public bool CanAnalyze => !IsScanning;

    [RelayCommand]
    public async Task AnalyzeAsync()
    {
        if (IsScanning)
        {
            return;
        }

        IsScanning = true;
        Summary = "Analisando o PC…";
        try
        {
            var report = await Task.Run(() => scanner.ScanAsync());
            Show(report);
            await config.SetAsync(ConfigKeys.LastScore, report.Score.ToString(Texts.PtBr));
            await config.SetAsync(ConfigKeys.LastScanAt, report.CreatedAt.ToString("O", Texts.PtBr));
            ReportUpdated?.Invoke(this, report);
        }
        finally
        {
            IsScanning = false;
        }
    }

    [RelayCommand]
    private async Task FixAsync(IssueViewModel issue)
    {
        if (issue.Issue.FixTweakId is not { } tweakId)
        {
            return;
        }

        issue.IsBusy = true;
        try
        {
            var simulate = await config.GetBoolAsync(ConfigKeys.SimulateMode);
            var result = await Task.Run(() => engine.ApplyAsync(tweakId, simulate));
            FixMessage = Texts.Result(result);
            issue.Message = result.Succeeded ? null : result.Message;
            if (result.Outcome is TweakOutcome.Aplicado or TweakOutcome.JaAplicado)
            {
                await AnalyzeAsync();
            }
        }
        finally
        {
            issue.IsBusy = false;
        }
    }

    [RelayCommand]
    private static void OpenLink(IssueViewModel issue)
    {
        if (issue.Issue.LinkUrl is { } url)
        {
            LinkOpener.Open(url);
        }
    }

    private void Show(DiagnosticReport report)
    {
        Score = report.Score;
        HasReport = true;
        var problems = report.Issues.Count(i => i.Severity != IssueSeverity.Info);
        var seconds = report.Duration.TotalSeconds.ToString("0.0", Texts.PtBr);
        Summary = problems switch
        {
            0 => $"Nenhum problema encontrado. Análise feita em {seconds} s.",
            1 => $"1 problema encontrado. Análise feita em {seconds} s.",
            _ => $"{problems} problemas encontrados. Análise feita em {seconds} s.",
        };
        Errors = report.Facts.Errors.Count > 0 ? string.Join(" ", report.Facts.Errors) : null;

        Issues.Clear();
        foreach (var issue in report.Issues)
        {
            Issues.Add(new IssueViewModel(issue));
        }

        Facts.Clear();
        foreach (var line in DescribeFacts(report.Facts))
        {
            Facts.Add(line);
        }
    }

    private static IEnumerable<FactLine> DescribeFacts(SystemFacts f)
    {
        if (f.Cpu is { } cpu)
        {
            yield return new("Processador", $"{cpu.Name} · {cpu.Cores} núcleos / {cpu.Threads} threads");
        }

        foreach (var gpu in f.Gpus)
        {
            var driver = gpu.DriverVersion is null ? string.Empty : $" · driver {gpu.DriverVersion}";
            var date = gpu.DriverDate is { } d ? $" de {d.ToString("dd/MM/yyyy", Texts.PtBr)}" : string.Empty;
            yield return new("Placa de vídeo", $"{gpu.Name}{driver}{date}");
        }

        if (f.Memory is { } mem)
        {
            var speed = mem.Modules.Select(m => m.ConfiguredSpeedMhz).Where(s => s > 0).DefaultIfEmpty(0).Max();
            var pentes = mem.Modules.Count == 1 ? "1 pente" : $"{mem.Modules.Count} pentes";
            yield return new("Memória RAM", $"{DiagnosticsAnalyzer.FormatGb(mem.TotalBytes)} · {pentes}{(speed > 0 ? $" · {speed} MHz" : string.Empty)} · {mem.InUsePercent}% em uso");
        }

        foreach (var d in f.Displays)
        {
            yield return new("Monitor", $"{d.FriendlyName} · {d.Width}x{d.Height} · {d.CurrentHz} Hz (máximo {d.MaxHz} Hz)");
        }

        if (f.Windows is { } w)
        {
            yield return new("Windows", $"{w.ProductName} {w.DisplayVersion} (build {w.Build})".Replace("  ", " ", StringComparison.Ordinal));
            yield return new("Plano de energia", w.ActivePowerPlan);
            yield return new("HAGS (agendamento de GPU)", w.HagsEnabled switch { true => "Ligado", false => "Desligado", _ => "Padrão do Windows" });
            yield return new("Integridade da Memória (VBS)", w.MemoryIntegrityEnabled switch { true => "Ligada", false => "Desligada", _ => "Não identificado" });
            yield return new("Apps na inicialização", w.StartupAppsCount.ToString(Texts.PtBr));
        }

        if (f.Cs2Executable is { } exe)
        {
            var disk = f.Cs2Disk is { } k
                ? k.Kind switch { DiskKind.Ssd => k.IsNvme ? " · SSD NVMe" : " · SSD", DiskKind.Hd => " · HD", _ => string.Empty }
                : string.Empty;
            yield return new("CS2", exe + disk);
        }
        else
        {
            yield return new("CS2", "Não encontrado");
        }

        yield return new("Gargalo (CPU ou GPU)", "Medido durante o jogo, chega com o Benchmark (Fase 4)");
    }
}
