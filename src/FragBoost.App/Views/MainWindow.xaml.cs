using System.Windows;
using System.Windows.Controls;
using FragBoost.App.Services;
using FragBoost.App.ViewModels;
using FragBoost.App.Views.Pages;
using FragBoost.Windows.Booster;
using Wpf.Ui.Abstractions;
using Wpf.Ui.Controls;
using NotifyIcon = Wpf.Ui.Tray.Controls.NotifyIcon;

namespace FragBoost.App.Views;

public partial class MainWindow : FluentWindow
{
    private readonly GameBoosterService _booster;
    private NotifyIcon? _tray;
    private GlobalHotkey? _hotkey;

    public MainWindow(INavigationViewPageProvider pageProvider, AppNavigator navigator, GameBoosterService booster, BenchmarkViewModel benchmark)
    {
        _booster = booster;
        InitializeComponent();
        RootNavigation.SetPageProviderService(pageProvider);
        navigator.View = RootNavigation;
        Loaded += (_, _) => RootNavigation.Navigate(typeof(DashboardPage));

        // Ícone na bandeja com o status do Game Booster (só no app de verdade, nunca nos testes).
        if (!App.IsUnderTest)
        {
            CreateTrayIcon();

            // Atalho global do benchmark (Ctrl+Shift+F9), para gravar sem sair do jogo.
            SourceInitialized += (_, _) =>
                _hotkey = GlobalHotkey.RegisterCtrlShiftF9(this, () => _ = benchmark.RecordFromHotkeyAsync());
            Closed += (_, _) => _hotkey?.Dispose();
        }
    }

    private void CreateTrayIcon()
    {
        var open = new System.Windows.Controls.MenuItem { Header = "Abrir o FragBoost" };
        open.Click += (_, _) => BringToFront();
        var exit = new System.Windows.Controls.MenuItem { Header = "Sair (desfaz o Game Booster)" };
        exit.Click += (_, _) => Close();

        _tray = new NotifyIcon
        {
            TooltipText = TrayText(),
            FocusOnLeftClick = true,
            MenuOnRightClick = true,
            Menu = new ContextMenu { Items = { open, exit } },
        };

        if (Content is Grid root)
        {
            root.Children.Add(_tray);
        }

        _booster.StatusChanged += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (_tray is not null)
            {
                _tray.TooltipText = TrayText();
            }
        });
        Closed += (_, _) => _tray?.Dispose();
    }

    private string TrayText() => $"FragBoost · Game Booster: {_booster.StatusText}";

    private void BringToFront()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
    }
}
