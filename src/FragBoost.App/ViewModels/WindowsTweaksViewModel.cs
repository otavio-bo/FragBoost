using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FragBoost.App.Services;
using FragBoost.Core.Engine;
using FragBoost.Core.Storage;
using FragBoost.Core.Tweaks;
using FragBoost.Windows.Startup;

namespace FragBoost.App.ViewModels;

/// <summary>Cartão de um ajuste: o que muda, por quê, risco, evidência e se reinicia.</summary>
public sealed partial class TweakCardViewModel(ITweak tweak) : ObservableObject
{
    public ITweak Tweak { get; } = tweak;

    public string Id => Tweak.Id;

    public string Name => Tweak.Name;

    public string Description => Tweak.Description;

    public string WhatChanges => Tweak.WhatChanges;

    public string EvidenceText => Texts.Evidence(Tweak.Evidence);

    public string RiskText => Texts.Risk(Tweak.Risk);

    public string RebootText => Tweak.RequiresReboot ? "Precisa reiniciar" : "Não precisa reiniciar";

    public bool IsExperimental => Tweak.Evidence == Evidence.Experimental;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsApplied), nameof(IsSupported), nameof(StateText), nameof(CanToggle))]
    private TweakState _state = TweakState.NaoAplicado;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanToggle))]
    private bool _isBusy;

    [ObservableProperty]
    private string? _message;

    public bool IsApplied => State == TweakState.Aplicado;

    public bool IsSupported => State != TweakState.NaoSuportado;

    public bool CanToggle => IsSupported && !IsBusy;

    public string StateText => Texts.State(State);

    /// <summary>Força a chave liga/desliga a voltar ao estado real depois de um clique.</summary>
    public void Resync() => OnPropertyChanged(nameof(IsApplied));
}

/// <summary>Um programa da inicialização do Windows, com chave liga/desliga.</summary>
public sealed partial class StartupAppItemViewModel(StartupEntry entry) : ObservableObject
{
    public StartupEntry Entry { get; private set; } = entry;

    public string Name => Entry.Name;

    public string Detail => Entry.IsProtected
        ? $"{Entry.SourceText} · programa de segurança, fica sempre ligado"
        : $"{Entry.SourceText} · {Entry.Command}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanToggle))]
    private bool _isBusy;

    [ObservableProperty]
    private string? _message;

    public bool IsEnabled => Entry.Enabled;

    /// <summary>Protegidos não são desligados, mas podem ser religados se alguém os desligou.</summary>
    public bool CanToggle => !IsBusy && (!Entry.IsProtected || !Entry.Enabled);

    public void Update(StartupEntry entry)
    {
        Entry = entry;
        OnPropertyChanged(nameof(IsEnabled));
        OnPropertyChanged(nameof(CanToggle));
    }

    public void Resync() => OnPropertyChanged(nameof(IsEnabled));
}

/// <summary>Tela Windows: catálogo de ajustes com chave liga/desliga e filtro por categoria.</summary>
public sealed partial class WindowsTweaksViewModel : ObservableObject
{
    public const string AllCategories = "Todas";

    private readonly TweakEngine _engine;
    private readonly ConfigService _config;
    private readonly IDialogService _dialogs;
    private readonly StartupAppsService _startup;
    private readonly List<TweakCardViewModel> _all;

    public WindowsTweaksViewModel(TweakEngine engine, ConfigService config, IDialogService dialogs, StartupAppsService startup)
    {
        _engine = engine;
        _startup = startup;
        _config = config;
        _dialogs = dialogs;
        // Ajustes sob demanda (CS2, Game Booster) têm tela própria e não entram no catálogo.
        _all = engine.Tweaks.Where(t => t is not IOnDemandTweak).Select(t => new TweakCardViewModel(t)).ToList();
    }

    public ObservableCollection<TweakCardViewModel> Cards { get; } = [];

    public IReadOnlyList<string> Categories { get; } = [AllCategories, "Windows", "CS2", "Rede"];

    /// <summary>Programas que abrem com o Windows (seção "Apps na inicialização").</summary>
    public ObservableCollection<StartupAppItemViewModel> StartupApps { get; } = [];

    [ObservableProperty]
    private string _startupSummary = string.Empty;

    [ObservableProperty]
    private string _selectedCategory = AllCategories;

    [ObservableProperty]
    private bool _simulateMode;

    [ObservableProperty]
    private bool _isLoading;

    partial void OnSelectedCategoryChanged(string value) => _ = RefreshAsync();

    [RelayCommand]
    public async Task RefreshAsync()
    {
        IsLoading = true;
        try
        {
            SimulateMode = await _config.GetBoolAsync(ConfigKeys.SimulateMode);
            var showExperimental = await _config.GetBoolAsync(ConfigKeys.ShowExperimental);
            var states = new Dictionary<string, TweakState>();
            foreach (var card in _all)
            {
                states[card.Id] = await Task.Run(() => _engine.DetectAsync(card.Id));
            }


            Cards.Clear();
            foreach (var card in _all.Where(c => Matches(c, showExperimental)))
            {
                card.State = states.TryGetValue(card.Id, out var s) ? s : TweakState.NaoSuportado;
                Cards.Add(card);
            }

            await LoadStartupAppsAsync();
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task ToggleAsync(TweakCardViewModel card)
    {
        card.IsBusy = true;
        try
        {
            if (card.IsApplied)
            {
                var result = await Task.Run(() => _engine.RevertAsync(card.Id));
                card.Message = result.Outcome == TweakOutcome.NadaParaReverter
                    ? "Isso já estava assim antes do FragBoost; não há mudança do app para desfazer."
                    : Texts.Result(result);
            }
            else
            {
                if (card.Tweak.Risk != RiskLevel.Baixo &&
                    !await _dialogs.ConfirmAsync(
                        card.Name,
                        $"{card.Description}\n\nO que muda: {card.WhatChanges}\n\n{card.RiskText}. {card.RebootText}.",
                        "Aplicar"))
                {
                    return;
                }

                var simulate = await _config.GetBoolAsync(ConfigKeys.SimulateMode);

                // Ajustes que reduzem a segurança pedem uma segunda confirmação, com o risco explicado.
                var riskAccepted = false;
                if (card.Tweak is ISecurityReducingTweak security && !simulate)
                {
                    if (!await _dialogs.ConfirmAsync("Tem certeza? Isso reduz a segurança", security.SecurityWarning, "Entendo o risco, aplicar"))
                    {
                        return;
                    }

                    riskAccepted = true;
                }

                var result = await Task.Run(() => _engine.ApplyAsync(card.Id, simulate, riskAccepted));
                card.Message = Texts.Result(result);
            }

            card.State = await Task.Run(() => _engine.DetectAsync(card.Id));
        }
        finally
        {
            card.IsBusy = false;
            card.Resync();
        }
    }

    [RelayCommand]
    private async Task ToggleStartupAppAsync(StartupAppItemViewModel item)
    {
        item.IsBusy = true;
        try
        {
            var enable = !item.IsEnabled;
            var result = await _startup.SetEnabledAsync(item.Entry, enable);
            item.Message = result.Outcome == TweakOutcome.Aplicado && !enable
                ? $"Desligado. \"{item.Name}\" não abre mais com o Windows a partir do próximo login. Para voltar, ligue de novo ou use Backups."
                : Texts.Result(result);
            if ((await _startup.ListAsync()).FirstOrDefault(e => e.Name == item.Name && e.Source == item.Entry.Source) is { } updated)
            {
                item.Update(updated);
            }

            UpdateStartupSummary();
        }
        finally
        {
            item.IsBusy = false;
            item.Resync();
        }
    }

    private async Task LoadStartupAppsAsync()
    {
        StartupApps.Clear();
        foreach (var entry in await _startup.ListAsync())
        {
            StartupApps.Add(new StartupAppItemViewModel(entry));
        }

        UpdateStartupSummary();
    }

    private void UpdateStartupSummary()
    {
        var enabled = StartupApps.Count(a => a.IsEnabled);
        StartupSummary = StartupApps.Count == 0
            ? "Nenhum programa abre com o Windows."
            : $"{enabled} de {StartupApps.Count} programas abrem com o Windows. Desligue os que você não usa: eles continuam instalados e você pode abrir quando quiser.";
    }

    private bool Matches(TweakCardViewModel card, bool showExperimental) =>
        (showExperimental || !card.IsExperimental)
        && (SelectedCategory == AllCategories || CategoryName(card.Tweak.Category) == SelectedCategory);

    private static string CategoryName(TweakCategory category) => category switch
    {
        TweakCategory.Cs2 => "CS2",
        _ => category.ToString(),
    };
}
