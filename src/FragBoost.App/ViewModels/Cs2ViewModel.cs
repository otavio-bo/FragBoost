using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FragBoost.App.Services;
using FragBoost.Core.Cs2;
using FragBoost.Core.Engine;
using FragBoost.Cs2;

namespace FragBoost.App.ViewModels;

/// <summary>Campo do editor visual do autoexec.</summary>
public sealed partial class AutoexecFieldViewModel(AutoexecSetting setting) : ObservableObject
{
    public AutoexecSetting Setting { get; } = setting;

    public string Label => $"{Setting.Label} ({Setting.Cvar})";

    public string Explanation => Setting.Explanation;

    /// <summary>Vazio = o autoexec não define (vale o padrão do jogo).</summary>
    [ObservableProperty]
    private string _value = string.Empty;
}

/// <summary>Caixa de uma opção de inicialização conhecida.</summary>
public sealed partial class LaunchOptionViewModel(LaunchOptionInfo info, Action changed) : ObservableObject
{
    public LaunchOptionInfo Info { get; } = info;

    public string Title => Info.Argument is null ? Info.Name : $"{Info.Name} {Info.Argument}";

    public string Explanation => Info.Explanation;

    public bool Recommended => Info.Recommended;

    [ObservableProperty]
    private bool _isChecked;

    internal bool Syncing { get; set; }

    partial void OnIsCheckedChanged(bool value)
    {
        if (!Syncing)
        {
            changed();
        }
    }
}

public sealed record VideoPresetItem(VideoPreset Preset)
{
    public string Name => Preset.Name;

    public string Description => Preset.Description;
}

/// <summary>Tela CS2: conta, autoexec, opções de inicialização e presets de vídeo.</summary>
public sealed partial class Cs2ViewModel : ObservableObject
{
    private readonly Cs2Service _cs2;
    private readonly IDialogService _dialogs;
    private Cs2Installation? _install;
    private bool _syncingOptions;

    public Cs2ViewModel(Cs2Service cs2, IDialogService dialogs)
    {
        _cs2 = cs2;
        _dialogs = dialogs;
        AutoexecFields = [.. AutoexecDocument.KnownSettings.Select(s => new AutoexecFieldViewModel(s))];
        LaunchOptions = [.. LaunchOptionsLine.Known.Select(o => new LaunchOptionViewModel(o, OnOptionToggled))];
        Presets = [.. VideoPresets.All.Select(p => new VideoPresetItem(p))];
    }

    public ObservableCollection<SteamAccount> Accounts { get; } = [];

    public ObservableCollection<AutoexecFieldViewModel> AutoexecFields { get; }

    public ObservableCollection<LaunchOptionViewModel> LaunchOptions { get; }

    public IReadOnlyList<VideoPresetItem> Presets { get; }

    [ObservableProperty]
    private bool _isFound;

    [ObservableProperty]
    private string _installText = "Procurando o CS2…";

    [ObservableProperty]
    private SteamAccount? _selectedAccount;

    [ObservableProperty]
    private string _autoexecText = string.Empty;

    [ObservableProperty]
    private bool _isTextMode;

    [ObservableProperty]
    private string _autoexecInfo = string.Empty;

    [ObservableProperty]
    private string _launchOptionsText = string.Empty;

    [ObservableProperty]
    private string? _launchOptionsWarning;

    [ObservableProperty]
    private string? _message;

    [ObservableProperty]
    private bool _isBusy;

    [RelayCommand]
    public async Task LoadAsync()
    {
        _install = await Task.Run(_cs2.Locate);
        IsFound = _install is not null;
        if (_install is null)
        {
            InstallText = "O CS2 não foi encontrado. Instale pela Steam ou abra a Steam uma vez para registrar as bibliotecas.";
            return;
        }

        InstallText = $"{_install.InstallDirectory}  ·  biblioteca {_install.LibraryPath}";
        var selected = await _cs2.GetSelectedAccountAsync();
        Accounts.Clear();
        foreach (var account in _cs2.Accounts(_install))
        {
            Accounts.Add(account);
        }

        SelectedAccount = Accounts.FirstOrDefault(a => a.AccountId == selected) ?? Accounts.FirstOrDefault();
        LoadAutoexec();
        LoadLaunchOptions();
    }

    partial void OnSelectedAccountChanged(SteamAccount? value)
    {
        if (value is not null)
        {
            _ = _cs2.SetSelectedAccountAsync(value.AccountId);
            LoadLaunchOptions();
        }
    }

    partial void OnIsTextModeChanged(bool value)
    {
        if (value)
        {
            AutoexecText = BuildAutoexec(); // leva o que foi editado nos campos para o texto
        }
        else
        {
            FillFields(AutoexecText);
        }
    }

    partial void OnLaunchOptionsTextChanged(string value)
    {
        var line = new LaunchOptionsLine(value);
        var problems = line.Problems();
        LaunchOptionsWarning = problems.Count > 0 ? string.Join(" ", problems) : null;
        if (_syncingOptions)
        {
            return;
        }

        foreach (var option in LaunchOptions)
        {
            option.Syncing = true;
            option.IsChecked = line.Has(option.Info.Name, option.Info.Argument);
            option.Syncing = false;
        }
    }

    [RelayCommand]
    private async Task SaveAutoexecAsync()
    {
        if (_install is null)
        {
            return;
        }

        var content = IsTextMode ? AutoexecText : BuildAutoexec();
        await RunAsync(async () =>
        {
            var result = await _cs2.SaveAutoexecAsync(_install, content);
            Message = Texts.Result(result);
            LoadAutoexec();
        });
    }

    [RelayCommand]
    private async Task SaveLaunchOptionsAsync()
    {
        if (_install is null || SelectedAccount is null)
        {
            return;
        }

        if (_cs2.IsSteamRunning)
        {
            var close = await _dialogs.ConfirmAsync(
                "Fechar a Steam",
                "A Steam precisa estar fechada para gravar as opções de inicialização (ela regrava o arquivo quando fecha). "
                + "Se você estiver jogando, salve e saia do jogo antes. Fechar a Steam agora?",
                "Fechar a Steam");
            if (!close)
            {
                return;
            }

            if (!await _cs2.CloseSteamAsync(_install))
            {
                Message = "A Steam não fechou. Feche pela bandeja do Windows e tente de novo.";
                return;
            }
        }

        await RunAsync(async () =>
        {
            var result = await _cs2.SaveLaunchOptionsAsync(_install, SelectedAccount.AccountId, LaunchOptionsText);
            Message = Texts.Result(result);
            LoadLaunchOptions();
        });
    }

    [RelayCommand]
    private async Task ApplyPresetAsync(VideoPresetItem item)
    {
        if (_install is null || SelectedAccount is null)
        {
            return;
        }

        if (_cs2.IsCs2Running)
        {
            Message = "Feche o CS2 antes de aplicar um preset: o jogo regrava as configurações de vídeo quando fecha.";
            return;
        }

        var changes = _cs2.PreviewVideoPreset(_install, SelectedAccount.AccountId, item.Preset);
        if (changes is null)
        {
            Message = "O arquivo de vídeo desta conta ainda não existe. Abra o CS2 uma vez com esta conta e tente de novo.";
            return;
        }

        if (changes.Count == 0)
        {
            Message = $"O preset \"{item.Name}\" já está aplicado.";
            return;
        }

        var list = string.Join("\n", changes.Select(c => $"• {c.Label}: {c.From} → {c.To}"));
        if (!await _dialogs.ConfirmAsync($"Preset \"{item.Name}\"", $"{item.Description}\n\nO que muda:\n{list}\n\nO arquivo anterior fica no backup.", "Aplicar preset"))
        {
            return;
        }

        await RunAsync(async () =>
        {
            var result = await _cs2.ApplyVideoPresetAsync(_install, SelectedAccount.AccountId, item.Preset);
            Message = Texts.Result(result);
        });
    }

    [RelayCommand]
    private void AddExecAutoexec()
    {
        var line = new LaunchOptionsLine(LaunchOptionsText);
        line.Add("+exec", "autoexec");
        LaunchOptionsText = line.Text;
    }

    private void OnOptionToggled()
    {
        var line = new LaunchOptionsLine(LaunchOptionsText);
        foreach (var option in LaunchOptions)
        {
            if (option.IsChecked)
            {
                line.Add(option.Info.Name, option.Info.Argument);
            }
            else
            {
                line.Remove(option.Info.Name, option.Info.Argument);
            }
        }

        _syncingOptions = true;
        LaunchOptionsText = line.Text;
        _syncingOptions = false;
    }

    private void LoadAutoexec()
    {
        if (_install is null)
        {
            return;
        }

        var text = _cs2.ReadAutoexec(_install);
        AutoexecText = text ?? string.Empty;
        FillFields(AutoexecText);
        AutoexecInfo = text is null
            ? $"Ainda não existe. Será criado em {Cs2Paths.Autoexec(_install)}."
            : Cs2Paths.Autoexec(_install);
    }

    private void LoadLaunchOptions()
    {
        if (_install is null || SelectedAccount is null)
        {
            return;
        }

        LaunchOptionsText = _cs2.ReadLaunchOptions(_install, SelectedAccount.AccountId) ?? string.Empty;
    }

    private void FillFields(string text)
    {
        var doc = new AutoexecDocument(text);
        foreach (var field in AutoexecFields)
        {
            field.Value = doc.Get(field.Setting.Cvar) ?? string.Empty;
        }
    }

    /// <summary>Texto atual com os valores dos campos (campo vazio remove o comando).</summary>
    private string BuildAutoexec()
    {
        var doc = new AutoexecDocument(AutoexecText);
        foreach (var field in AutoexecFields)
        {
            if (string.IsNullOrWhiteSpace(field.Value))
            {
                doc.Remove(field.Setting.Cvar);
            }
            else
            {
                doc.Set(field.Setting.Cvar, field.Value.Trim());
            }
        }

        return doc.Text;
    }

    private async Task RunAsync(Func<Task> action)
    {
        IsBusy = true;
        try
        {
            await action();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or InvalidOperationException)
        {
            Message = "Não foi possível concluir: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
