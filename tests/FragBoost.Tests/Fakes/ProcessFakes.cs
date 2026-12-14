using System.Diagnostics;
using FragBoost.Windows.Processes;

namespace FragBoost.Tests.Fakes;

/// <summary>Processos em memória: nada é fechado, aberto ou alterado de verdade.</summary>
public sealed class FakeProcessControl : IProcessControl
{
    private int _nextId = 1000;

    public List<RunningProcess> Running { get; } = [];

    public Dictionary<int, ProcessPriorityClass> Priorities { get; } = [];

    public List<string> Closed { get; } = [];

    public List<string> Started { get; } = [];

    /// <summary>Simula um app que se recusa a fechar.</summary>
    public HashSet<string> RefuseToClose { get; } = new(StringComparer.OrdinalIgnoreCase);

    public RunningProcess Add(string name, string? path = null, bool hasWindow = true)
    {
        var process = new RunningProcess(_nextId++, name, path ?? $@"C:\Apps\{name}\{name}.exe", hasWindow);
        Running.Add(process);
        Priorities[process.Id] = ProcessPriorityClass.Normal;
        return process;
    }

    public void Exit(int processId)
    {
        Running.RemoveAll(p => p.Id == processId);
        Priorities.Remove(processId);
    }

    public IReadOnlyList<RunningProcess> GetProcesses(string name) =>
        Running.Where(p => p.Name.Equals(ProtectedProcesses.Normalize(name), StringComparison.OrdinalIgnoreCase)).ToList();

    public IReadOnlyList<RunningProcess> GetWindowedApps() => Running.Where(p => p.HasWindow).ToList();

    public void Close(string name, TimeSpan grace)
    {
        if (ProtectedProcesses.IsProtected(name))
        {
            throw new InvalidOperationException("protegido");
        }

        Closed.Add(name);
        if (!RefuseToClose.Contains(name))
        {
            Running.RemoveAll(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        }
    }

    public void StartAsUser(string path)
    {
        Started.Add(path);
        Add(Path.GetFileNameWithoutExtension(path), path);
    }

    public ProcessPriorityClass? GetPriority(int processId) =>
        Priorities.TryGetValue(processId, out var p) ? p : null;

    public void SetPriority(int processId, ProcessPriorityClass priority)
    {
        if (!Priorities.ContainsKey(processId))
        {
            throw new InvalidOperationException("O processo não está mais aberto.");
        }

        Priorities[processId] = priority;
    }
}

/// <summary>Observador controlado pelo teste: o teste "abre" e "fecha" o jogo.</summary>
public sealed class FakeProcessWatcher : IProcessWatcher
{
    public event EventHandler<int>? Started;

    public event EventHandler<int>? Stopped;

    public List<int> Ids { get; } = [];

    public bool IsWatching { get; private set; }

    public IReadOnlyList<int> RunningIds() => Ids.ToList();

    public void Start() => IsWatching = true;

    public void Stop() => IsWatching = false;

    public void Dispose() => Stop();

    public void GameStarted(int pid)
    {
        Ids.Add(pid);
        Started?.Invoke(this, pid);
    }

    public void GameStopped(int pid)
    {
        Ids.Remove(pid);
        Stopped?.Invoke(this, pid);
    }
}
