using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FragBoost.Windows.Booster;
using FragBoost.Windows.Power;
using FragBoost.Windows.Processes;

namespace FragBoost.App.ViewModels;

public sealed record PowerPlanOption(Guid? Id, string Name);

/// <summary>Tela Game Booster: ativação automática, apps para fechar, plano de energia de jogo.</summary>
public sealed partial class GameBoosterViewModel : ObservableObject
{
    private readonly GameBoosterService _booster;
    private readonly IPowerPlanService _power;
    private readonly IProcessControl _processes;
    private bool _loading;

    public GameBoosterViewModel(GameBoosterService booster, IPowerPlanService power, IProcessControl processes)
    {
        _booster = booster;
        _power = power;
        _processes = processes;
        _booster.StatusChanged += (_, _) => OnUi(RefreshStatus);
        RefreshStatus();
    }

    public ObservableCollection<PowerPlanOption> PowerPlans { get; } = [];

    public ObservableCollection<string> AppsToClose { get; } = [];

    public ObservableCollection<string> RunningApps { get; } = [];

    public ObservableCollection<string> LastMessages { get; } = [];

    [ObservableProperty]
    private bool _autoEnabled;

    [ObservableProperty]
    private PowerPlanOption? _selectedPlan;

    [ObservableProperty]
    private bool _raisePriority;

    [ObservableProperty]
    private bool _pauseIndexing;

    [ObservableProperty]
    private bool _purgeStandbyList;

    [ObservableProperty]
    private string? _selectedRunningApp;

    [ObservableProperty]
    private string _newAppName = string.Empty;

    [ObservableProperty]
    private string _statusText = string.Empty;

    [ObservableProperty]
    private bool _isActive;

    [ObservableProperty]
    private string? _message;

    public async Task LoadAsync()
    {
        _loading = true;
        try
        {
            var settings = await _booster.LoadSettingsAsync();
            PowerPlans.Clear();
            PowerPlans.Add(new PowerPlanOption(null, "Não trocar o plano de energia"));
            foreach (var plan in await Task.Run(_power.GetPlans))
            {
                PowerPlans.Add(new PowerPlanOption(plan.Id, plan.Name));
            }

            AutoEnabled = settings.AutoEnabled;
            SelectedPlan = PowerPlans.FirstOrDefault(p => p.Id == settings.PowerPlanId) ?? PowerPlans[0];
            RaisePriority = settings.RaiseCs2Priority;
            PauseIndexing = settings.PauseIndexing;
            PurgeStandbyList = settings.PurgeStandbyList;
            AppsToClose.Clear();
            foreach (var app in settings.AppsToClose)
            {
                AppsToClose.Add(app);
            }

            await RefreshRunningAppsAsync();
        }
        finally
        {
            _loading = false;
        }

        RefreshStatus();
    }

    partial void OnAutoEnabledChanged(bool value) => _ = SaveAsync();

    partial void OnSelectedPlanChanged(PowerPlanOption? value) => _ = SaveAsync();

    partial void OnRaisePriorityChanged(bool value) => _ = SaveAsync();

    partial void OnPauseIndexingChanged(bool value) => _ = SaveAsync();

    partial void OnPurgeStandbyListChanged(bool value) => _ = SaveAsync();

    [RelayCommand]
    private async Task RefreshRunningAppsAsync()
    {
        var apps = await Task.Run(_processes.GetWindowedApps);
        RunningApps.Clear();
        foreach (var name in apps.Select(a => a.Name).Where(n => !AppsToClose.Contains(n, StringComparer.OrdinalIgnoreCase)))
        {
            RunningApps.Add(name);
        }
    }

    [RelayCommand]
    private async Task AddAppAsync()
    {
        var name = ProtectedProcesses.Normalize(string.IsNullOrWhiteSpace(NewAppName) ? SelectedRunningApp ?? string.Empty : NewAppName);
        if (name.Length == 0)
        {
            return;
        }

        if (ProtectedProcesses.IsProtected(name))
        {
            Message = $"\"{name}\" é protegido: o FragBoost nunca fecha programas do Windows, de segurança, a Steam ou anti-cheats.";
            return;
        }

        if (!AppsToClose.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            AppsToClose.Add(name);
            RunningApps.Remove(name);
        }

        NewAppName = string.Empty;
        Message = null;
        await SaveAsync();
    }

    [RelayCommand]
    private async Task AddOneDriveAsync()
    {
        NewAppName = "OneDrive";
        await AddAppAsync();
    }

    [RelayCommand]
    private async Task RemoveAppAsync(string name)
    {
        AppsToClose.Remove(name);
        await SaveAsync();
        await RefreshRunningAppsAsync();
    }

    [RelayCommand]
    private async Task ActivateNowAsync()
    {
        await Task.Run(() => _booster.ActivateAsync());
        RefreshStatus();
    }

    [RelayCommand]
    private async Task DeactivateNowAsync()
    {
        await Task.Run(_booster.DeactivateAsync);
        RefreshStatus();
    }

    private async Task SaveAsync()
    {
        if (_loading)
        {
            return;
        }

        await _booster.SaveSettingsAsync(new BoosterSettings
        {
            AutoEnabled = AutoEnabled,
            PowerPlanId = SelectedPlan?.Id,
            AppsToClose = [.. AppsToClose],
            RaiseCs2Priority = RaisePriority,
            PauseIndexing = PauseIndexing,
            PurgeStandbyList = PurgeStandbyList,
        });
        RefreshStatus();
    }

    private void RefreshStatus()
    {
        StatusText = _booster.StatusText;
        IsActive = _booster.Status == BoosterStatus.Ativo;
        LastMessages.Clear();
        foreach (var line in _booster.LastMessages)
        {
            LastMessages.Add(line);
        }
    }

    private static void OnUi(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            dispatcher.BeginInvoke(action);
        }
    }
}
