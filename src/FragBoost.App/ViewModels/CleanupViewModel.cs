using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FragBoost.App.Services;
using FragBoost.Core.Storage;
using FragBoost.Windows.Cleanup;

namespace FragBoost.App.ViewModels;

/// <summary>Um grupo da limpeza, com o tamanho calculado.</summary>
public sealed partial class CleanupTargetViewModel(CleanupTarget target) : ObservableObject
{
    public CleanupTarget Target { get; } = target;

    public string Name => Target.Name;

    public string Description => Target.Description;

    public string? Warning => Target.Warning;

    [ObservableProperty]
    private bool _isSelected = target.SelectedByDefault;

    [ObservableProperty]
    private string _sizeText = "Calculando...";

    [ObservableProperty]
    private string? _result;

    public CleanupScan? Scan { get; private set; }

    public void Show(CleanupScan scan)
    {
        Scan = scan;
        SizeText = scan.Items.Count == 0
            ? "Nada para limpar"
            : $"{CleanupService.FormatSize(scan.Bytes)} · {scan.Files} arquivo(s)";
    }
}

/// <summary>Tela Limpeza: mostra o tamanho de cada grupo e manda o escolhido para a Lixeira.</summary>
public sealed partial class CleanupViewModel(CleanupService cleanup, ConfigService config, IDialogService dialogs, TimeProvider time) : ObservableObject
{
    public ObservableCollection<CleanupTargetViewModel> Targets { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CleanCommand))]
    private bool _isBusy;

    [ObservableProperty]
    private string _summary = string.Empty;

    [ObservableProperty]
    private bool _simulateMode;

    [RelayCommand]
    public async Task ScanAsync()
    {
        IsBusy = true;
        try
        {
            SimulateMode = await config.GetBoolAsync(ConfigKeys.SimulateMode);
            if (Targets.Count == 0)
            {
                foreach (var target in await Task.Run(cleanup.Targets))
                {
                    Targets.Add(new CleanupTargetViewModel(target));
                }
            }

            foreach (var item in Targets)
            {
                item.SizeText = "Calculando...";
                item.Show(await Task.Run(() => cleanup.Scan(item.Target, time.GetUtcNow())));
            }

            UpdateSummary();
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanClean))]
    private async Task CleanAsync()
    {
        var chosen = Targets.Where(t => t.IsSelected && t.Scan is { Items.Count: > 0 }).ToList();
        if (chosen.Count == 0)
        {
            Summary = "Nada escolhido para limpar.";
            return;
        }

        var blocked = chosen.Select(t => cleanup.BlockReason(t.Target)).OfType<string>().FirstOrDefault();
        if (blocked is not null)
        {
            Summary = blocked;
            return;
        }

        var total = chosen.Sum(t => t.Scan!.Bytes);
        var warnings = chosen.Select(t => t.Warning).OfType<string>().Distinct().ToList();
        var simulate = await config.GetBoolAsync(ConfigKeys.SimulateMode);
        if (!simulate && !await dialogs.ConfirmAsync(
                "Limpar arquivos",
                $"{CleanupService.FormatSize(total)} vão para a Lixeira:\n\n{string.Join("\n", chosen.Select(t => $"• {t.Name}: {CleanupService.FormatSize(t.Scan!.Bytes)}"))}"
                + (warnings.Count > 0 ? "\n\n" + string.Join("\n", warnings) : string.Empty)
                + "\n\nArquivos em uso ficam onde estão.",
                "Limpar"))
        {
            return;
        }

        IsBusy = true;
        try
        {
            long removed = 0;
            foreach (var item in chosen)
            {
                var result = await cleanup.CleanAsync(item.Scan!, simulate);
                removed += result.BytesRemoved;
                item.Result = result.Simulated
                    ? $"Modo Simular: {CleanupService.FormatSize(result.BytesRemoved)} iriam para a Lixeira."
                    : $"{CleanupService.FormatSize(result.BytesRemoved)} na Lixeira" + (result.ItemsSkipped > 0 ? $"; {result.ItemsSkipped} item(ns) em uso ficaram." : ".");
            }

            foreach (var item in chosen)
            {
                item.Show(await Task.Run(() => cleanup.Scan(item.Target, time.GetUtcNow())));
            }

            Summary = simulate
                ? $"Modo Simular: nada foi apagado ({CleanupService.FormatSize(removed)} seriam liberados)."
                : $"Pronto: {CleanupService.FormatSize(removed)} enviados para a Lixeira. Para recuperar algo, abra a Lixeira; esvazie quando quiser liberar o espaço.";
        }
        catch (InvalidOperationException ex)
        {
            Summary = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanClean() => !IsBusy;

    private void UpdateSummary()
    {
        var selected = Targets.Where(t => t.IsSelected && t.Scan is not null).Sum(t => t.Scan!.Bytes);
        Summary = $"Escolhidos: {CleanupService.FormatSize(selected)}. Nada é apagado de vez: tudo vai para a Lixeira.";
    }
}
