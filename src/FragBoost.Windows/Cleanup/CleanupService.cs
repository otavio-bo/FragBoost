using System.Runtime.InteropServices;
using FragBoost.Core.Cs2;
using FragBoost.Core.Storage;
using FragBoost.Windows.Processes;
using Microsoft.Extensions.Logging;

namespace FragBoost.Windows.Cleanup;

/// <summary>Um grupo de pastas cujo conteúdo pode ser limpo. As pastas em si ficam.</summary>
/// <param name="MinimumAge">Itens mexidos há menos tempo que isso ficam (podem estar em uso por um instalador, por exemplo).</param>
/// <param name="NeedsCs2Closed">Só limpa com o CS2 fechado.</param>
public sealed record CleanupTarget(
    string Id,
    string Name,
    string Description,
    IReadOnlyList<string> Folders,
    bool SelectedByDefault,
    string? Warning,
    TimeSpan MinimumAge,
    bool NeedsCs2Closed);

/// <summary>O que seria apagado: os itens de primeiro nível dentro das pastas, com o tamanho total.</summary>
public sealed record CleanupScan(CleanupTarget Target, long Bytes, int Files, IReadOnlyList<string> Items);

public sealed record CleanupResult(string TargetId, long BytesRemoved, int ItemsRemoved, int ItemsSkipped, bool Simulated);

/// <summary>Manda um arquivo ou pasta para a Lixeira. Fake nos testes.</summary>
public interface IRecycleBin
{
    /// <summary>True se o item saiu do lugar. Itens em uso ficam e devolvem false.</summary>
    bool SendToRecycleBin(string path);
}

/// <summary>
/// Limpeza: sempre mostra o tamanho antes de apagar, manda para a Lixeira quando o Windows permite e registra no
/// histórico. Nunca toca em arquivos do jogo nem fora das pastas da lista.
/// </summary>
public sealed class CleanupService(
    IRecycleBin recycleBin,
    IProcessControl processes,
    HistoryService history,
    ILogger<CleanupService> logger,
    Func<IReadOnlyList<CleanupTarget>> targets)
{
    public const string HistoryId = "limpeza";

    public IReadOnlyList<CleanupTarget> Targets() => targets();

    /// <summary>Calcula o tamanho, sem apagar nada.</summary>
    public CleanupScan Scan(CleanupTarget target, DateTimeOffset now)
    {
        var items = new List<string>();
        long bytes = 0;
        var files = 0;
        foreach (var folder in target.Folders.Where(Directory.Exists))
        {
            foreach (var entry in SafeEnumerate(() => Directory.EnumerateFileSystemEntries(folder)))
            {
                var (entryBytes, entryFiles, newest) = Measure(entry);
                if (now - newest < target.MinimumAge)
                {
                    continue;
                }

                items.Add(entry);
                bytes += entryBytes;
                files += entryFiles;
            }
        }

        return new CleanupScan(target, bytes, files, items);
    }

    public string? BlockReason(CleanupTarget target) =>
        target.NeedsCs2Closed && processes.GetProcesses("cs2").Count > 0 ? "Feche o CS2 para limpar o cache de shader." : null;

    public async Task<CleanupResult> CleanAsync(CleanupScan scan, bool simulate, CancellationToken cancellationToken = default)
    {
        if (BlockReason(scan.Target) is { } reason)
        {
            throw new InvalidOperationException(reason);
        }

        if (simulate)
        {
            await history.AddAsync(HistoryId, HistoryAction.Aplicar, "simulado", null, null,
                $"{scan.Target.Name}: {FormatSize(scan.Bytes)} seriam enviados para a Lixeira (modo Simular).", cancellationToken).ConfigureAwait(false);
            return new CleanupResult(scan.Target.Id, scan.Bytes, scan.Items.Count, 0, Simulated: true);
        }

        var allowed = scan.Target.Folders.Select(f => Path.GetFullPath(f).TrimEnd('\\') + "\\").ToList();
        long removedBytes = 0;
        int removed = 0, skipped = 0;
        await Task.Run(
            () =>
            {
                foreach (var item in scan.Items)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var full = Path.GetFullPath(item);
                    if (!allowed.Any(a => full.StartsWith(a, StringComparison.OrdinalIgnoreCase)))
                    {
                        throw new InvalidOperationException($"{item} está fora das pastas da limpeza.");
                    }

                    var (size, _, _) = Measure(full);
                    if (recycleBin.SendToRecycleBin(full) && !File.Exists(full) && !Directory.Exists(full))
                    {
                        removed++;
                        removedBytes += size;
                    }
                    else
                    {
                        skipped++;
                    }
                }
            },
            cancellationToken).ConfigureAwait(false);

        var detail = $"{scan.Target.Name}: {FormatSize(removedBytes)} enviados para a Lixeira ({removed} itens"
            + (skipped > 0 ? $"; {skipped} em uso ficaram)" : ")");
        await history.AddAsync(HistoryId, HistoryAction.Aplicar, "sucesso", null, null, detail, CancellationToken.None).ConfigureAwait(false);
        logger.LogInformation("Limpeza: {Detail}", detail);
        return new CleanupResult(scan.Target.Id, removedBytes, removed, skipped, Simulated: false);
    }

    public static string FormatSize(long bytes) => bytes switch
    {
        >= 1L << 30 => (bytes / (double)(1L << 30)).ToString("0.0 'GB'", System.Globalization.CultureInfo.GetCultureInfo("pt-BR")),
        >= 1L << 20 => (bytes / (double)(1L << 20)).ToString("0 'MB'", System.Globalization.CultureInfo.GetCultureInfo("pt-BR")),
        _ => (bytes / 1024.0).ToString("0 'KB'", System.Globalization.CultureInfo.GetCultureInfo("pt-BR")),
    };

    /// <summary>Alvos padrão deste PC.</summary>
    public static IReadOnlyList<CleanupTarget> DefaultTargets(ICs2Locator cs2)
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var localLow = Path.Combine(Path.GetDirectoryName(local) ?? local, "LocalLow");
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        var systemDrive = Path.GetPathRoot(windows) ?? @"C:\";
        const string shaderWarning = "As primeiras partidas depois da limpeza podem travar enquanto o cache é refeito.";

        var list = new List<CleanupTarget>
        {
            new("temp.usuario", "Arquivos temporários do usuário",
                "Sobras de instaladores e programas na sua pasta Temp.",
                [Path.GetTempPath()], true, null, TimeSpan.FromDays(1), false),
            new("temp.windows", "Arquivos temporários do Windows",
                "Sobras de atualizações e instaladores em Windows\\Temp.",
                [Path.Combine(windows, "Temp")], true, null, TimeSpan.FromDays(1), false),
            new("drivers.sobras", "Sobras de instaladores de driver",
                "Pastas que os instaladores da AMD e da NVIDIA extraem e não apagam, e downloads antigos de driver da NVIDIA.",
                [Path.Combine(systemDrive, "AMD"), Path.Combine(systemDrive, "NVIDIA"), Path.Combine(programData, "NVIDIA Corporation", "Downloader")],
                true, null, TimeSpan.FromDays(1), false),
            new("shader.placa", "Cache de shader da placa de vídeo",
                "Shaders guardados pelo Windows e pelo driver (DirectX, AMD, NVIDIA, Intel). Limpar ajuda quando há travadas depois de trocar de driver.",
                [Path.Combine(local, "D3DSCache"), Path.Combine(local, "AMD", "DxCache"), Path.Combine(local, "AMD", "DxcCache"),
                 Path.Combine(local, "AMD", "VkCache"), Path.Combine(local, "NVIDIA", "DXCache"), Path.Combine(local, "NVIDIA", "GLCache"),
                 Path.Combine(localLow, "Intel", "ShaderCache")],
                false, shaderWarning, TimeSpan.Zero, true),
        };

        if (cs2.Locate() is { } install)
        {
            list.Add(new CleanupTarget("shader.cs2", "Cache de shader do CS2 (Steam)",
                "Shaders do CS2 que a Steam baixa e guarda. Ela refaz o cache sozinha.",
                [Path.Combine(install.LibraryPath, "steamapps", "shadercache", "730")],
                false, shaderWarning, TimeSpan.Zero, true));
        }

        return list;
    }

    private (long Bytes, int Files, DateTimeOffset Newest) Measure(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var info = new FileInfo(path);
                return (info.Length, 1, info.LastWriteTimeUtc);
            }

            var dir = new DirectoryInfo(path);
            long bytes = 0;
            var files = 0;
            DateTimeOffset newest = dir.LastWriteTimeUtc;
            foreach (var file in SafeEnumerate(() => dir.EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })))
            {
                bytes += file.Length;
                files++;
                if (file.LastWriteTimeUtc > newest)
                {
                    newest = file.LastWriteTimeUtc;
                }
            }

            return (bytes, files, newest);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogDebug(ex, "Ignorado na limpeza: {Path}", path);
            return (0, 0, DateTimeOffset.MaxValue); // não dá para medir: fica fora da lista
        }
    }

    private static IEnumerable<T> SafeEnumerate<T>(Func<IEnumerable<T>> source)
    {
        IEnumerator<T> enumerator;
        try
        {
            enumerator = source().GetEnumerator();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            yield break;
        }

        using (enumerator)
        {
            while (true)
            {
                try
                {
                    if (!enumerator.MoveNext())
                    {
                        yield break;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    yield break;
                }

                yield return enumerator.Current;
            }
        }
    }
}

/// <summary>Lixeira do Windows via SHFileOperation (FOF_ALLOWUNDO), sem janelas de confirmação.</summary>
public sealed partial class WindowsRecycleBin : IRecycleBin
{
    private const uint FoDelete = 3;
    private const ushort FofSilent = 0x0004;
    private const ushort FofNoConfirmation = 0x0010;
    private const ushort FofAllowUndo = 0x0040;
    private const ushort FofNoErrorUi = 0x0400;

    public unsafe bool SendToRecycleBin(string path)
    {
        var from = path + "\0\0"; // lista terminada em dois nulos
        fixed (char* pFrom = from)
        {
            var op = new ShFileOpStruct
            {
                Func = FoDelete,
                From = pFrom,
                Flags = FofAllowUndo | FofNoConfirmation | FofSilent | FofNoErrorUi,
            };
            return SHFileOperationW(&op) == 0 && op.AnyOperationsAborted == 0;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private unsafe struct ShFileOpStruct
    {
        public IntPtr Hwnd;
        public uint Func;
        public char* From;
        public char* To;
        public ushort Flags;
        public int AnyOperationsAborted;
        public IntPtr NameMappings;
        public char* ProgressTitle;
    }

    [LibraryImport("shell32.dll")]
    private static unsafe partial int SHFileOperationW(ShFileOpStruct* fileOp);
}
