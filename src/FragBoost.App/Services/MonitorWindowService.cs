using System.IO;
using FragBoost.App.ViewModels;
using FragBoost.App.Views;
using FragBoost.Telemetry;
using Microsoft.Extensions.Logging;

namespace FragBoost.App.Services;

/// <summary>Abre a janela compacta do monitor e salva o relatório da sessão quando ela fecha.</summary>
public interface IMonitorWindowService
{
    /// <summary>Disparado quando a janela fecha: a sessão salva, ou null se o jogo quase não rodou.</summary>
    event EventHandler<BenchmarkSession?>? SessionSaved;

    void Show();
}

public sealed class MonitorWindowService(LiveMonitorService monitor, ILogger<MonitorWindowService> logger) : IMonitorWindowService
{
    private MonitorWindow? _window;

    public event EventHandler<BenchmarkSession?>? SessionSaved;

    public void Show()
    {
        if (_window is not null)
        {
            _window.Activate();
            return;
        }

        _window = new MonitorWindow(new MonitorViewModel(monitor));
        _window.Closed += async (_, _) =>
        {
            _window = null;
            try
            {
                SessionSaved?.Invoke(this, await monitor.StopAsync());
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
            {
                logger.LogError(ex, "Não foi possível salvar o relatório do monitor");
                SessionSaved?.Invoke(this, null);
            }
        };
        monitor.Start();
        _window.Show();
    }
}
