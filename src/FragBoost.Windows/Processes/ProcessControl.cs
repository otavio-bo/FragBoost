using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace FragBoost.Windows.Processes;

public sealed record RunningProcess(int Id, string Name, string? Path, bool HasWindow);

/// <summary>Processos do Windows. Interface para os testes nunca fecharem apps de verdade.</summary>
public interface IProcessControl
{
    /// <summary>Processos com esse nome (sem ".exe"; maiúsculas não importam).</summary>
    IReadOnlyList<RunningProcess> GetProcesses(string name);

    /// <summary>Apps com janela aberta, para a lista do Game Booster.</summary>
    IReadOnlyList<RunningProcess> GetWindowedApps();

    /// <summary>Pede para o app fechar; se não fechar dentro de <paramref name="grace"/>, encerra à força.</summary>
    void Close(string name, TimeSpan grace);

    /// <summary>Abre um programa como usuário comum (o FragBoost roda como administrador).</summary>
    void StartAsUser(string path);

    ProcessPriorityClass? GetPriority(int processId);

    void SetPriority(int processId, ProcessPriorityClass priority);
}

/// <summary>Processos que o FragBoost nunca fecha, mesmo que estejam na lista do usuário.</summary>
public static class ProtectedProcesses
{
    private static readonly HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        // Windows
        "System", "Idle", "smss", "csrss", "wininit", "winlogon", "services", "lsass", "svchost",
        "dwm", "explorer", "fontdrvhost", "sihost", "ctfmon", "audiodg", "conhost", "RuntimeBroker",
        "taskhostw", "spoolsv", "dllhost", "Registry", "MemCompression",
        // Segurança: o app nunca desliga Defender ou firewall
        "MsMpEng", "NisSrv", "MpDefenderCoreService", "SecurityHealthService", "SecurityHealthSystray", "SgrmBroker",
        // Jogo, Steam e anti-cheats
        "cs2", "steam", "steamwebhelper", "steamservice", "gameoverlayui", "gameoverlayui64",
        "FACEIT", "faceit_ac", "faceitservice", "vgc", "vgtray", "EasyAntiCheat", "EasyAntiCheat_EOS", "BEService",
        // O próprio app
        "FragBoost",
    };

    public static bool IsProtected(string name) => Names.Contains(Normalize(name));

    /// <summary>"Discord.exe" → "Discord".</summary>
    public static string Normalize(string name)
    {
        var trimmed = name.Trim();
        return trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? trimmed[..^4] : trimmed;
    }
}

/// <summary>
/// Implementação real. Regra de segurança: processos são abertos só com
/// PROCESS_QUERY_LIMITED_INFORMATION (nome do arquivo), PROCESS_SET_INFORMATION (prioridade) ou
/// PROCESS_TERMINATE (fechar à força). Nunca com permissão de ler ou escrever memória, em nenhum processo.
/// </summary>
public sealed partial class WindowsProcessControl : IProcessControl
{
    private const uint QueryLimitedInformation = 0x1000;
    private const uint SetInformation = 0x0200;

    public IReadOnlyList<RunningProcess> GetProcesses(string name)
    {
        var normalized = ProtectedProcesses.Normalize(name);
        return Process.GetProcessesByName(normalized).Select(Describe).ToList();
    }

    public IReadOnlyList<RunningProcess> GetWindowedApps() =>
        Process.GetProcesses()
            .Select(Describe)
            .Where(p => p.HasWindow && !ProtectedProcesses.IsProtected(p.Name))
            .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    public void Close(string name, TimeSpan grace)
    {
        var normalized = ProtectedProcesses.Normalize(name);
        if (ProtectedProcesses.IsProtected(normalized))
        {
            throw new InvalidOperationException($"\"{normalized}\" é protegido e nunca é fechado pelo FragBoost.");
        }

        foreach (var process in Process.GetProcessesByName(normalized))
        {
            using (process)
            {
                try
                {
                    process.CloseMainWindow();
                }
                catch (InvalidOperationException)
                {
                    // já fechou
                }
            }
        }

        var deadline = DateTime.UtcNow + grace;
        while (DateTime.UtcNow < deadline && Process.GetProcessesByName(normalized).Length > 0)
        {
            Thread.Sleep(250);
        }

        foreach (var process in Process.GetProcessesByName(normalized))
        {
            using (process)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                    process.WaitForExit(TimeSpan.FromSeconds(5));
                }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
                {
                    // já fechou ou o Windows não deixou; a verificação do ajuste aponta isso
                }
            }
        }
    }

    public void StartAsUser(string path)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("Programa não encontrado para reabrir.", path);
        }

        // Pelo Explorer o programa abre como o usuário, sem herdar o administrador do FragBoost.
        using var _ = Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = false });
    }

    public ProcessPriorityClass? GetPriority(int processId)
    {
        using var handle = Open(processId, QueryLimitedInformation);
        if (handle is null)
        {
            return null;
        }

        var value = GetPriorityClass(handle);
        return value == 0 ? null : (ProcessPriorityClass)value;
    }

    public void SetPriority(int processId, ProcessPriorityClass priority)
    {
        using var handle = Open(processId, SetInformation | QueryLimitedInformation)
                           ?? throw new InvalidOperationException("O processo não está mais aberto.");
        if (!SetPriorityClass(handle, (uint)priority))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }

    private static RunningProcess Describe(Process process)
    {
        using (process)
        {
            bool hasWindow;
            try
            {
                hasWindow = process.MainWindowHandle != IntPtr.Zero;
            }
            catch (InvalidOperationException)
            {
                hasWindow = false;
            }

            return new RunningProcess(process.Id, process.ProcessName, ImagePath(process.Id), hasWindow);
        }
    }

    private static string? ImagePath(int processId)
    {
        using var handle = Open(processId, QueryLimitedInformation);
        if (handle is null)
        {
            return null;
        }

        Span<char> buffer = stackalloc char[1024];
        var size = (uint)buffer.Length;
        unsafe
        {
            fixed (char* pointer = buffer)
            {
                return QueryFullProcessImageName(handle, 0, pointer, ref size) ? new string(pointer, 0, (int)size) : null;
            }
        }
    }

    private static SafeProcessHandle? Open(int processId, uint access)
    {
        var handle = OpenProcess(access, false, (uint)processId);
        if (handle.IsInvalid)
        {
            handle.Dispose();
            return null;
        }

        return handle;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, char* buffer, ref uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial uint GetPriorityClass(SafeProcessHandle process);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetPriorityClass(SafeProcessHandle process, uint priorityClass);
}

/// <summary>Handle de processo fechado automaticamente.</summary>
public sealed class SafeProcessHandle : Microsoft.Win32.SafeHandles.SafeHandleZeroOrMinusOneIsInvalid
{
    public SafeProcessHandle()
        : base(ownsHandle: true)
    {
    }

    protected override bool ReleaseHandle() => CloseHandle(handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}
