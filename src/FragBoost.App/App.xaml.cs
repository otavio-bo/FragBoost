using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using FragBoost.App.Services;
using FragBoost.App.ViewModels;
using FragBoost.App.Views;
using FragBoost.App.Views.Pages;
using FragBoost.Core.Cs2;
using FragBoost.Core.Diagnostics;
using FragBoost.Core.Engine;
using FragBoost.Core.Storage;
using FragBoost.Core.Tweaks;
using FragBoost.Cs2;
using FragBoost.Windows.Booster;
using FragBoost.Windows.Cleanup;
using FragBoost.Windows.Diagnostics;
using FragBoost.Windows.Display;
using FragBoost.Windows.Gpu;
using FragBoost.Windows.Input;
using FragBoost.Windows.Memory;
using FragBoost.Windows.Network;
using FragBoost.Windows.Power;
using FragBoost.Windows.Processes;
using FragBoost.Windows.Registry;
using FragBoost.Windows.Restore;
using FragBoost.Windows.Services;
using FragBoost.Windows.Startup;
using FragBoost.Windows.Tweaks;
using FragBoost.Telemetry;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;
using Wpf.Ui.DependencyInjection;
using MessageBox = System.Windows.MessageBox;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;

namespace FragBoost.App;

public partial class App : Application
{
    /// <summary>Laranja de destaque do FragBoost.</summary>
    public static readonly Color AccentColor = Color.FromRgb(0xFF, 0x7A, 0x1A);

    private IHost? _host;

    /// <summary>
    /// Ligado pelos testes: o app não inicia de verdade (não toca em %AppData%\FragBoost) e erros de
    /// interface derrubam o teste em vez de abrir uma caixa de diálogo na tela.
    /// </summary>
    internal static bool IsUnderTest { get; set; }

    private async void OnStartup(object sender, StartupEventArgs e)
    {
        if (IsUnderTest)
        {
            return;
        }

        var paths = AppPaths.Default;
        paths.EnsureCreated();

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .Enrich.FromLogContext()
            .WriteTo.File(
                Path.Combine(paths.LogsDirectory, "fragboost-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}",
                formatProvider: System.Globalization.CultureInfo.InvariantCulture)
            .CreateLogger();

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            Log.Fatal(args.ExceptionObject as Exception, "Erro não tratado");

        try
        {
            Log.Information("FragBoost {Version} iniciando", typeof(App).Assembly.GetName().Version);

            _host = BuildHost(paths);
            await _host.Services.GetRequiredService<FragBoostDatabase>().InitializeAsync();
            await _host.StartAsync();

            ApplicationThemeManager.Apply(ApplicationTheme.Dark, WindowBackdropType.Mica, false);
            ApplicationAccentColorManager.Apply(AccentColor, ApplicationTheme.Dark);

            var window = _host.Services.GetRequiredService<MainWindow>();
            MainWindow = window;

            // "Iniciar com o Windows" abre com --minimized: fica na bandeja até o usuário abrir.
            if (e.Args.Contains("--minimized", StringComparer.OrdinalIgnoreCase))
            {
                window.WindowState = WindowState.Minimized;
            }

            window.Show();

            try
            {
                await _host.Services.GetRequiredService<GameBoosterService>().StartAsync();
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Game Booster não iniciou");
            }

            _ = CheckForUpdateAsync(_host.Services);
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "Falha ao iniciar");
            MessageBox.Show(
                $"O FragBoost não conseguiu iniciar.\n\n{ex.Message}\n\nDetalhes em {paths.LogsDirectory}",
                "FragBoost",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    /// <summary>Só se o usuário ligou "Procurar atualizações": no máximo uma vez por dia, e instalar sempre pergunta.</summary>
    private static async Task CheckForUpdateAsync(IServiceProvider services)
    {
        try
        {
            var update = await Task.Run(() => services.GetRequiredService<UpdateService>().CheckAsync(automatic: true));
            if (update is not null)
            {
                await services.GetRequiredService<SettingsViewModel>().OfferAsync(update);
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Não foi possível procurar atualização");
        }
    }

    private static IHost BuildHost(AppPaths paths)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            ContentRootPath = AppContext.BaseDirectory,
        });

        builder.Logging.ClearProviders();
        builder.Services.AddSerilog();
        ConfigureServices(builder.Services, paths);
        return builder.Build();
    }

    /// <summary>Registro de todos os serviços do app. Também usado pelo teste de navegação.</summary>
    internal static void ConfigureServices(IServiceCollection services, AppPaths paths)
    {
        // Armazenamento local
        services.AddSingleton(paths);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(_ => new FragBoostDatabase(paths.DatabasePath));
        services.AddSingleton<SnapshotService>();
        services.AddSingleton<HistoryService>();
        services.AddSingleton<ConfigService>();

        // Sistema (somente estas classes tocam no Windows)
        services.AddSingleton<IRegistryAccess, WindowsRegistryAccess>();
        services.AddSingleton<IRestorePointService, WindowsRestorePointService>();
        services.AddSingleton<IPowerPlanService, WindowsPowerPlanService>();
        services.AddSingleton<IDisplayService, WindowsDisplayService>();
        services.AddSingleton<IMouseSettings, WindowsMouseSettings>();
        services.AddSingleton<IGpuAdapterInfo, WmiGpuAdapterInfo>();
        services.AddSingleton<ICs2Locator, SteamLocator>();
        services.AddSingleton<IProcessControl, WindowsProcessControl>();
        services.AddSingleton<IProcessWatcher>(sp => new WmiProcessWatcher("cs2.exe", sp.GetRequiredService<ILogger<WmiProcessWatcher>>()));
        services.AddSingleton<IVisualEffects, WindowsVisualEffects>();
        services.AddSingleton<IMemoryLists, WindowsMemoryLists>();
        services.AddSingleton<IServiceControl, WindowsServiceControl>();
        services.AddSingleton<IAutoStart, ScheduledTaskAutoStart>();
        services.AddSingleton<IPinger, SystemPinger>();
        services.AddSingleton<INetworkAdapterInfo, WindowsNetworkAdapterInfo>();
        services.AddSingleton<IRecycleBin, WindowsRecycleBin>();

        // Ajustes: um registro por ajuste, na ordem do catálogo
        services.AddSingleton<ITweak, HighPerformancePowerPlanTweak>();
        services.AddSingleton<ITweak, GameModeTweak>();
        services.AddSingleton<ITweak, MaxRefreshRateTweak>();
        services.AddSingleton<ITweak, Cs2GpuPreferenceTweak>();
        services.AddSingleton<ITweak, GameDvrTweak>();
        services.AddSingleton<ITweak, PointerPrecisionTweak>();
        services.AddSingleton<ITweak, HagsTweak>();
        services.AddSingleton<ITweak, Cs2FullscreenOptimizationsTweak>();
        services.AddSingleton<ITweak, VisualEffectsTweak>();
        services.AddSingleton<ITweak, MemoryIntegrityTweak>();
        services.AddSingleton<ITweak, NetworkThrottlingTweak>();
        services.AddSingleton<ITweak, NagleTweak>();

        // Ajustes sob demanda (telas CS2 e Game Booster). Ficam fora do catálogo da tela Windows.
        AddOnDemandTweak<AutoexecTweak>(services);
        AddOnDemandTweak<VideoConfigTweak>(services);
        AddOnDemandTweak<LaunchOptionsTweak>(services);
        AddOnDemandTweak<BoosterPowerPlanTweak>(services);
        AddOnDemandTweak<BoosterCloseAppsTweak>(services);
        AddOnDemandTweak<Cs2PriorityTweak>(services);
        AddOnDemandTweak<BoosterPauseIndexingTweak>(services);
        AddOnDemandTweak<StartupAppsTweak>(services);

        // Motor (singleton = uma sessão por execução do app) e diagnóstico
        services.AddSingleton<TweakEngine>();
        services.AddSingleton<ISystemScanner, SystemScanner>();
        services.AddSingleton<Cs2Service>();
        services.AddSingleton<GameBoosterService>();
        services.AddSingleton(sp => new StartupAppsReader(sp.GetRequiredService<IRegistryAccess>()));
        services.AddSingleton<StartupAppsService>();
        services.AddSingleton<AutoStartService>();
        services.AddSingleton<NetworkTestService>();
        services.AddSingleton(sp => new CleanupService(
            sp.GetRequiredService<IRecycleBin>(),
            sp.GetRequiredService<IProcessControl>(),
            sp.GetRequiredService<HistoryService>(),
            sp.GetRequiredService<ILogger<CleanupService>>(),
            () => CleanupService.DefaultTargets(sp.GetRequiredService<ICs2Locator>())));
        services.AddSingleton<UpdateService>();

        // Telemetria: PresentMon (FPS e frametime) e sensores. Nada é injetado no jogo.
        services.AddSingleton<IFrameCapture, PresentMonCapture>(sp => new PresentMonCapture(sp.GetRequiredService<ILogger<PresentMonCapture>>()));
        services.AddSingleton<ISensorService, LibreHardwareSensorService>();
        services.AddSingleton<BenchmarkRepository>();
        services.AddSingleton<BenchmarkService>();
        services.AddSingleton<LiveMonitorService>();

        // Interface
        services.AddNavigationViewPageProvider();
        services.AddSingleton<AppNavigator>();
        services.AddSingleton<IAppNavigator>(sp => sp.GetRequiredService<AppNavigator>());
        services.AddSingleton<IDialogService, WpfUiDialogService>();
        services.AddSingleton<IMonitorWindowService, MonitorWindowService>();
        services.AddSingleton<MainWindow>();
        services.AddSingleton<DashboardViewModel>();
        services.AddSingleton<DiagnosticsViewModel>();
        services.AddSingleton<WindowsTweaksViewModel>();
        services.AddSingleton<BackupsViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<Cs2ViewModel>();
        services.AddSingleton<GameBoosterViewModel>();
        services.AddSingleton<BenchmarkViewModel>();
        services.AddSingleton<NetworkViewModel>();
        services.AddSingleton<CleanupViewModel>();
        services.AddSingleton<DashboardPage>();
        services.AddSingleton<DiagnosticsPage>();
        services.AddSingleton<Cs2Page>();
        services.AddSingleton<WindowsTweaksPage>();
        services.AddSingleton<GameBoosterPage>();
        services.AddSingleton<BenchmarkPage>();
        services.AddSingleton<NetworkPage>();
        services.AddSingleton<CleanupPage>();
        services.AddSingleton<BackupsPage>();
        services.AddSingleton<SettingsPage>();
    }

    /// <summary>Registra o ajuste como ele mesmo (para as telas configurarem o alvo) e como ITweak (para o motor).</summary>
    private static void AddOnDemandTweak<T>(IServiceCollection services)
        where T : class, ITweak
    {
        services.AddSingleton<T>();
        services.AddSingleton<ITweak>(sp => sp.GetRequiredService<T>());
    }

    private void OnExit(object sender, ExitEventArgs e)
    {
        Log.Information("FragBoost encerrando");
        if (_host is not null)
        {
            // Síncrono de propósito: o processo termina logo depois deste evento.
            // Primeiro desfaz o que o Game Booster aplicou (reabrir apps pode levar alguns segundos).
            var booster = _host.Services.GetRequiredService<GameBoosterService>();
            if (!Task.Run(booster.StopAsync).Wait(TimeSpan.FromSeconds(30)))
            {
                Log.Warning("Game Booster não terminou de desfazer ao fechar; será desfeito na próxima abertura");
            }

            Task.Run(() => _host.StopAsync(TimeSpan.FromSeconds(5))).GetAwaiter().GetResult();
            _host.Dispose();
        }

        Log.CloseAndFlush();
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        if (IsUnderTest)
        {
            return; // não trata: o teste falha com o erro original
        }

        Log.Error(e.Exception, "Erro não tratado na interface");
        MessageBox.Show(
            $"Ocorreu um erro inesperado:\n\n{e.Exception.Message}\n\nO erro foi registrado no log.",
            "FragBoost",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
        e.Handled = true;
    }
}
