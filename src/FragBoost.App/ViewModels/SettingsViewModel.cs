using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FragBoost.App.Services;
using FragBoost.Core.Storage;
using FragBoost.Core.Updates;
using FragBoost.Windows.Startup;

namespace FragBoost.App.ViewModels;

/// <summary>Configurações: modo Simular, Experimentais, iniciar com o Windows e atualização opcional.</summary>
public sealed partial class SettingsViewModel(
    ConfigService config,
    AutoStartService autoStart,
    UpdateService updates,
    IDialogService dialogs) : ObservableObject
{
    private bool _loading;

    [ObservableProperty]
    private bool _simulateMode;

    [ObservableProperty]
    private bool _showExperimental;

    [ObservableProperty]
    private bool _startWithWindows;

    [ObservableProperty]
    private bool _checkUpdates;

    [ObservableProperty]
    private string? _autoStartMessage;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckNowCommand))]
    private bool _isChecking;

    [ObservableProperty]
    private string _updateStatus = string.Empty;

    public string VersionText => $"Versão {UpdateChecker.FormatVersion(UpdateService.CurrentVersion)}";

    public bool UpdatesConfigured => updates.IsConfigured;

    public async Task LoadAsync()
    {
        _loading = true;
        try
        {
            SimulateMode = await config.GetBoolAsync(ConfigKeys.SimulateMode);
            ShowExperimental = await config.GetBoolAsync(ConfigKeys.ShowExperimental);
            CheckUpdates = await config.GetBoolAsync(ConfigKeys.CheckUpdates);
            StartWithWindows = !App.IsUnderTest && await autoStart.IsEnabledAsync();
            UpdateStatus = updates.IsConfigured
                ? $"Procura só em github.com/{UpdateService.Repository}/releases. Baixar e instalar sempre pede confirmação."
                : "Esta versão não tem um endereço de atualização configurado. Baixe versões novas pela página oficial do projeto.";
        }
        finally
        {
            _loading = false;
        }
    }

    partial void OnSimulateModeChanged(bool value)
    {
        if (!_loading)
        {
            _ = config.SetBoolAsync(ConfigKeys.SimulateMode, value);
        }
    }

    partial void OnShowExperimentalChanged(bool value)
    {
        if (!_loading)
        {
            _ = config.SetBoolAsync(ConfigKeys.ShowExperimental, value);
        }
    }

    partial void OnCheckUpdatesChanged(bool value)
    {
        if (!_loading)
        {
            _ = config.SetBoolAsync(ConfigKeys.CheckUpdates, value);
        }
    }

    partial void OnStartWithWindowsChanged(bool value)
    {
        if (!_loading)
        {
            _ = SetAutoStartAsync(value);
        }
    }

    [RelayCommand(CanExecute = nameof(CanCheck))]
    private async Task CheckNowAsync()
    {
        IsChecking = true;
        try
        {
            var update = await Task.Run(() => updates.CheckAsync(automatic: false));
            if (update is null)
            {
                UpdateStatus = "Você já está na versão mais recente.";
                return;
            }

            await OfferAsync(update);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Net.Http.HttpRequestException or TaskCanceledException or System.IO.InvalidDataException or System.IO.IOException)
        {
            UpdateStatus = "Não foi possível procurar atualização: " + ex.Message;
        }
        finally
        {
            IsChecking = false;
        }
    }

    /// <summary>Pergunta se quer instalar; se sim, baixa, confere e abre o instalador, e fecha o app.</summary>
    public async Task OfferAsync(UpdateInfo update)
    {
        var version = UpdateChecker.FormatVersion(update.Version);
        UpdateStatus = $"Versão {version} disponível.";
        if (!await dialogs.ConfirmAsync(
                "Atualização disponível",
                $"A versão {version} do FragBoost está disponível ({update.PageUrl}).\n\nBaixar e instalar agora? O instalador é conferido (hash SHA-256) antes de abrir, e o FragBoost fecha para a instalação.",
                "Baixar e instalar"))
        {
            return;
        }

        try
        {
            UpdateStatus = "Baixando...";
            await Task.Run(() => updates.DownloadAndRunAsync(update));
            Application.Current?.Shutdown();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Net.Http.HttpRequestException or TaskCanceledException or System.IO.InvalidDataException or System.IO.IOException or System.ComponentModel.Win32Exception)
        {
            UpdateStatus = "A atualização não foi instalada: " + ex.Message;
        }
    }

    private bool CanCheck() => !IsChecking && updates.IsConfigured;

    private async Task SetAutoStartAsync(bool value)
    {
        try
        {
            var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Caminho do FragBoost desconhecido.");
            await autoStart.SetAsync(value, exe);
            AutoStartMessage = value
                ? "O FragBoost vai abrir minimizado na bandeja quando você entrar no Windows, sem pedir confirmação do UAC."
                : "O FragBoost não abre mais com o Windows.";
        }
        catch (InvalidOperationException ex)
        {
            AutoStartMessage = ex.Message;
            _loading = true;
            StartWithWindows = !value;
            _loading = false;
        }
    }
}
