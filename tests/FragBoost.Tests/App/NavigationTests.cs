using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using FluentAssertions;
using FragBoost.App.Views;
using FragBoost.Core.Storage;
using Microsoft.Extensions.DependencyInjection;
using Wpf.Ui.Controls;

namespace FragBoost.Tests.App;

/// <summary>
/// Critério de aceite da Fase 1: o app navega entre todas as telas.
/// Abre a MainWindow de verdade (fora da área visível, sem roubar o foco) e navega por cada item do menu.
/// Não aplica nada: só monta a interface.
/// </summary>
public sealed class NavigationTests
{
    [Fact]
    public void Navega_por_todas_as_telas_do_menu()
    {
        var log = RunOnStaThread(() =>
        {
            var visited = new List<string>();
            var dataDir = Path.Combine(Path.GetTempPath(), "FragBoost.Tests", Guid.NewGuid().ToString("N"));

            FragBoost.App.App.IsUnderTest = true;
            var app = new FragBoost.App.App();
            app.InitializeComponent(); // carrega o tema (ThemesDictionary + ControlsDictionary)

            var services = new ServiceCollection();
            services.AddLogging();
            FragBoost.App.App.ConfigureServices(services, new AppPaths(dataDir));
            using var provider = services.BuildServiceProvider();

            // Banco temporário criado como o app faz ao iniciar (o Painel lê a última nota ao abrir).
            var paths = provider.GetRequiredService<AppPaths>();
            paths.EnsureCreated();
            Task.Run(() => provider.GetRequiredService<FragBoostDatabase>().InitializeAsync()).GetAwaiter().GetResult();

            var window = provider.GetRequiredService<MainWindow>();
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = -20000;
            window.Top = -20000;
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.Show();
            WaitUntil(() => window.IsLoaded);

            var items = window.RootNavigation.MenuItems.OfType<NavigationViewItem>()
                .Concat(window.RootNavigation.FooterMenuItems.OfType<NavigationViewItem>())
                .ToList();
            items.Should().HaveCount(10, "as 9 telas do projeto e a Limpeza (Fase 5)");

            // O app abre no Painel.
            var dashboard = (Page)provider.GetRequiredService(items[0].TargetPageType!);
            WaitUntil(() => dashboard.IsLoaded).Should().BeTrue("o app deve abrir no Painel");

            // Visita as outras 9 telas e volta ao Painel no fim.
            Page previous = dashboard;
            foreach (var item in items.Skip(1).Append(items[0]))
            {
                item.TargetPageType.Should().NotBeNull($"o item \"{item.Content}\" precisa abrir uma tela");
                window.RootNavigation.Navigate(item.TargetPageType!).Should().BeTrue($"navegar para \"{item.Content}\"");

                var page = (Page)provider.GetRequiredService(item.TargetPageType!);
                WaitUntil(() => page.IsLoaded && !previous.IsLoaded).Should().BeTrue($"a tela \"{item.Content}\" deve substituir a anterior");
                visited.Add($"{item.Content} -> {page.Title}");
                previous = page;
            }

            window.Close();
            Dispatcher.CurrentDispatcher.InvokeShutdown();
            TryDelete(dataDir);
            return visited;
        });

        log.Should().Equal(
            "Diagnóstico -> Diagnóstico",
            "CS2 -> CS2",
            "Windows -> Windows",
            "Game Booster -> Game Booster",
            "Benchmark -> Benchmark",
            "Rede -> Rede",
            "Limpeza -> Limpeza",
            "Backups -> Backups",
            "Configurações -> Configurações",
            "Painel -> Painel");
    }

    private static bool WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                return false;
            }

            DoEvents();
        }

        return true;
    }

    private static void DoEvents()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () => frame.Continue = false);
        Dispatcher.PushFrame(frame);
    }

    private static T RunOnStaThread<T>(Func<T> action)
    {
        T result = default!;
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                result = action();
            }
            catch (Exception ex)
            {
                error = ExceptionDispatchInfo.Capture(ex);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        error?.Throw();
        return result;
    }

    private static void TryDelete(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }
}
