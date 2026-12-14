using System.Diagnostics;
using System.Management;
using Microsoft.Extensions.Logging;

namespace FragBoost.Windows.Processes;

/// <summary>Avisa quando um processo (o cs2.exe) abre e fecha.</summary>
public interface IProcessWatcher : IDisposable
{
    event EventHandler<int>? Started;

    event EventHandler<int>? Stopped;

    /// <summary>Ids dos processos com esse nome abertos agora.</summary>
    IReadOnlyList<int> RunningIds();

    void Start();

    void Stop();
}

/// <summary>
/// Eventos de início e fim de processo do WMI (Win32_ProcessStartTrace / StopTrace, exigem
/// administrador). Se o WMI recusar, verifica a lista de processos a cada 2 segundos.
/// Só observa: não abre o processo do jogo.
/// </summary>
public sealed class WmiProcessWatcher(string executableName, ILogger<WmiProcessWatcher> logger) : IProcessWatcher
{
    private readonly object _lock = new();
    private ManagementEventWatcher? _startWatcher;
    private ManagementEventWatcher? _stopWatcher;
    private Timer? _pollTimer;
    private HashSet<int> _known = [];

    public event EventHandler<int>? Started;

    public event EventHandler<int>? Stopped;

    public string ExecutableName { get; } = executableName;

    private string ProcessName => ProtectedProcesses.Normalize(ExecutableName);

    public IReadOnlyList<int> RunningIds()
    {
        var processes = Process.GetProcessesByName(ProcessName);
        try
        {
            return processes.Select(p => p.Id).ToList();
        }
        finally
        {
            foreach (var p in processes)
            {
                p.Dispose();
            }
        }
    }

    public void Start()
    {
        lock (_lock)
        {
            if (_startWatcher is not null || _pollTimer is not null)
            {
                return;
            }

            _known = [.. RunningIds()];
            try
            {
                var name = ExecutableName.Replace("'", string.Empty, StringComparison.Ordinal);
                _startWatcher = new ManagementEventWatcher(new WqlEventQuery($"SELECT ProcessID FROM Win32_ProcessStartTrace WHERE ProcessName = '{name}'"));
                _stopWatcher = new ManagementEventWatcher(new WqlEventQuery($"SELECT ProcessID FROM Win32_ProcessStopTrace WHERE ProcessName = '{name}'"));
                _startWatcher.EventArrived += (_, e) => Raise(Started, e);
                _stopWatcher.EventArrived += (_, e) => Raise(Stopped, e);
                _startWatcher.Start();
                _stopWatcher.Start();
                logger.LogInformation("Observando {Exe} por eventos do WMI", ExecutableName);
            }
            catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
            {
                DisposeWatchers();
                logger.LogWarning(ex, "WMI indisponível; observando {Exe} a cada 2 segundos", ExecutableName);
                _pollTimer = new Timer(_ => Poll(), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
            }
        }
    }

    public void Stop()
    {
        lock (_lock)
        {
            DisposeWatchers();
            _pollTimer?.Dispose();
            _pollTimer = null;
        }
    }

    public void Dispose() => Stop();

    private void Raise(EventHandler<int>? handler, EventArrivedEventArgs e)
    {
        var id = Convert.ToInt32(e.NewEvent["ProcessID"], System.Globalization.CultureInfo.InvariantCulture);
        handler?.Invoke(this, id);
    }

    private void Poll()
    {
        HashSet<int> now = [.. RunningIds()];
        int[] started;
        int[] stopped;
        lock (_lock)
        {
            started = now.Except(_known).ToArray();
            stopped = _known.Except(now).ToArray();
            _known = now;
        }

        foreach (var id in started)
        {
            Started?.Invoke(this, id);
        }

        foreach (var id in stopped)
        {
            Stopped?.Invoke(this, id);
        }
    }

    private void DisposeWatchers()
    {
        foreach (var watcher in new[] { _startWatcher, _stopWatcher })
        {
            if (watcher is null)
            {
                continue;
            }

            try
            {
                watcher.Stop();
            }
            catch (ManagementException)
            {
                // já parado
            }

            watcher.Dispose();
        }

        _startWatcher = null;
        _stopWatcher = null;
    }
}
