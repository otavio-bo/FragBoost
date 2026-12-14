using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FragBoost.App.Services;
using FragBoost.Core.Engine;
using FragBoost.Core.Storage;
using FragBoost.Core.Tweaks;

namespace FragBoost.App.ViewModels;

/// <summary>Uma mudança ainda ativa (snapshot não revertido).</summary>
public sealed record ActiveChangeItem(string TweakId, string Name, string AppliedAt);

/// <summary>Uma linha do histórico, com valor antigo e novo.</summary>
public sealed record HistoryItem(string When, string Name, string Action, string Result, string Details);

/// <summary>Tela Backups: mudanças ativas, "Desfazer este", "Desfazer tudo" e histórico.</summary>
public sealed partial class BackupsViewModel(
    TweakEngine engine,
    SnapshotService snapshots,
    HistoryService history,
    IDialogService dialogs) : ObservableObject
{
    public ObservableCollection<ActiveChangeItem> ActiveChanges { get; } = [];

    public ObservableCollection<HistoryItem> History { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveChanges))]
    private int _activeCount;

    [ObservableProperty]
    private bool _hasHistory;

    [ObservableProperty]
    private string? _message;

    [ObservableProperty]
    private bool _isBusy;

    public bool HasActiveChanges => ActiveCount > 0;

    public string? RestorePointText => engine.SessionRestorePoint?.Message;

    [RelayCommand]
    public async Task RefreshAsync()
    {
        var active = await snapshots.GetAllActiveAsync();
        ActiveChanges.Clear();
        foreach (var group in active.GroupBy(s => s.TweakId))
        {
            var first = group.MinBy(s => s.Id)!;
            ActiveChanges.Add(new ActiveChangeItem(group.Key, NameOf(group.Key), Texts.Date(first.CreatedAt)));
        }

        ActiveCount = ActiveChanges.Count;

        History.Clear();
        foreach (var entry in await history.GetAllAsync())
        {
            History.Add(new HistoryItem(
                Texts.Date(entry.CreatedAt),
                NameOf(entry.TweakId),
                entry.Action == HistoryAction.Aplicar ? "Aplicado" : "Desfeito",
                ResultText(entry.Result),
                Details(entry)));
        }

        HasHistory = History.Count > 0;
        OnPropertyChanged(nameof(RestorePointText));
    }

    [RelayCommand]
    private async Task UndoOneAsync(ActiveChangeItem item)
    {
        IsBusy = true;
        try
        {
            var result = await Task.Run(() => engine.RevertAsync(item.TweakId));
            Message = Texts.Result(result);
            await RefreshAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task UndoAllAsync()
    {
        if (ActiveCount == 0)
        {
            return;
        }

        var confirmed = await dialogs.ConfirmAsync(
            "Desfazer tudo",
            $"Isso volta {ActiveCount} {(ActiveCount == 1 ? "ajuste" : "ajustes")} aos valores de antes do FragBoost. Continuar?",
            "Desfazer tudo");
        if (!confirmed)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var results = await Task.Run(() => engine.RevertAllAsync());
            var failed = results.Where(r => !r.Succeeded).ToList();
            Message = failed.Count == 0
                ? "Tudo desfeito: os valores originais foram restaurados."
                : $"{results.Count - failed.Count} desfeitos; {failed.Count} com problema: " + string.Join(" ", failed.Select(f => f.Message));
            await RefreshAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private string NameOf(string tweakId) => tweakId switch
    {
        FragBoost.Windows.Cleanup.CleanupService.HistoryId => "Limpeza",
        FragBoost.Windows.Startup.AutoStartService.HistoryId => "Iniciar com o Windows",
        _ => engine.Tweaks.FirstOrDefault(t => t.Id == tweakId)?.Name ?? tweakId,
    };

    private static string ResultText(string result) => result switch
    {
        "sucesso" => "Sucesso",
        "falhou_revertido" => "Falhou; valores originais restaurados",
        "falhou_sem_reverter" => "Falhou; restauração automática também falhou",
        "falhou" => "Falhou",
        "simulado" => "Simulado (nada alterado)",
        _ => result,
    };

    private static string Details(HistoryEntry entry)
    {
        static string Format(string? json) => json is null
            ? "—"
            : string.Join(", ", Snapshot.DeserializeValues(json).Select(kv => $"{Short(kv.Key)} = {kv.Value ?? "(não existia)"}"));

        static string Short(string key) => key.Contains('\\', StringComparison.Ordinal) ? key[(key.LastIndexOf('\\') + 1)..] : key;

        var text = $"Antes: {Format(entry.OldValuesJson)}  →  Depois: {Format(entry.NewValuesJson)}";
        return entry.Detail is null ? text : $"{text}  ({entry.Detail})";
    }
}
