using FragBoost.Windows.Processes;
using FragBoost.Windows.Registry;
using Microsoft.Win32;

namespace FragBoost.Windows.Startup;

/// <summary>Onde o Windows encontra o programa que abre ao iniciar.</summary>
public enum StartupSource
{
    RegistroDoUsuario,
    RegistroDoPc,
    RegistroDoPc32,
    PastaDoUsuario,
    PastaDoPc,
}

/// <summary>Um programa que abre com o Windows.</summary>
public sealed record StartupEntry(string Name, string Command, StartupSource Source, bool Enabled, bool IsProtected)
{
    public const string ApprovedRoot = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved";

    /// <summary>Onde o Windows (e o Gerenciador de Tarefas) guarda se o item está ligado ou desligado.</summary>
    public RegistryHive ApprovedHive => Source is StartupSource.RegistroDoUsuario or StartupSource.PastaDoUsuario
        ? RegistryHive.CurrentUser
        : RegistryHive.LocalMachine;

    public string ApprovedKey => ApprovedRoot + Source switch
    {
        StartupSource.RegistroDoPc32 => @"\Run32",
        StartupSource.PastaDoUsuario or StartupSource.PastaDoPc => @"\StartupFolder",
        _ => @"\Run",
    };

    public string SourceText => Source switch
    {
        StartupSource.RegistroDoUsuario => "Só para você",
        StartupSource.PastaDoUsuario => "Pasta Inicializar (só para você)",
        StartupSource.PastaDoPc => "Pasta Inicializar (todos os usuários)",
        _ => "Todos os usuários",
    };
}

/// <summary>Lê os programas que abrem com o Windows (as mesmas fontes do Gerenciador de Tarefas). Só leitura.</summary>
public sealed class StartupAppsReader(
    IRegistryAccess registry,
    Func<StartupSource, IEnumerable<string>>? listFolder = null)
{
    private static readonly (StartupSource Source, RegistryHive Hive, string Key)[] RunKeys =
    [
        (StartupSource.RegistroDoUsuario, RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run"),
        (StartupSource.RegistroDoPc, RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run"),
        (StartupSource.RegistroDoPc32, RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run"),
    ];

    /// <summary>Nunca desligados pelo app: o ícone e os serviços de segurança do Windows e de antivírus.</summary>
    private static readonly string[] ProtectedWords = ["SecurityHealth", "Windows Defender", "MsMpEng", "Antivirus", "Antivírus"];

    private readonly Func<StartupSource, IEnumerable<string>> _listFolder = listFolder ?? ListStartupFolder;

    public IReadOnlyList<StartupEntry> List()
    {
        var result = new List<StartupEntry>();
        foreach (var (source, hive, key) in RunKeys)
        {
            foreach (var name in registry.GetValueNames(hive, key).Where(n => !string.IsNullOrEmpty(n)))
            {
                var command = registry.GetValue(hive, key, name)?.Data as string ?? string.Empty;
                result.Add(Create(name, command, source));
            }
        }

        foreach (var source in new[] { StartupSource.PastaDoUsuario, StartupSource.PastaDoPc })
        {
            foreach (var file in _listFolder(source).Where(f => !string.Equals(f, "desktop.ini", StringComparison.OrdinalIgnoreCase)))
            {
                result.Add(Create(file, file, source));
            }
        }

        return result.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private StartupEntry Create(string name, string command, StartupSource source)
    {
        var draft = new StartupEntry(name, command, source, Enabled: true, IsProtected: IsProtected(name, command));
        return draft with { Enabled = !StartupApprovedValue.IsDisabled(registry.GetValue(draft.ApprovedHive, draft.ApprovedKey, name)) };
    }

    /// <summary>
    /// Programas de segurança, do Windows e anti-cheats não são desligados (podem ser religados).
    /// A Steam fica de fora: abrir ou não com o Windows é escolha comum do usuário.
    /// </summary>
    internal static bool IsProtected(string name, string command)
    {
        if (ProtectedWords.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase) || command.Contains(w, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        var exe = ProtectedProcesses.Normalize(ExecutableName(command));
        return ProtectedProcesses.IsProtected(exe) && !exe.StartsWith("steam", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Nome do executável de uma linha de comando ("C:\x\App.exe" --opção → App.exe).</summary>
    internal static string ExecutableName(string command)
    {
        var text = command.Trim();
        string path;
        if (text.StartsWith('"'))
        {
            var end = text.IndexOf('"', 1);
            path = end > 0 ? text[1..end] : text.Trim('"');
        }
        else
        {
            var exe = text.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            path = exe > 0 ? text[..(exe + 4)] : text.Split(' ')[0];
        }

        return Path.GetFileName(path);
    }

    private static IEnumerable<string> ListStartupFolder(StartupSource source)
    {
        var folder = Environment.GetFolderPath(source == StartupSource.PastaDoUsuario
            ? Environment.SpecialFolder.Startup
            : Environment.SpecialFolder.CommonStartup);
        return Directory.Exists(folder) ? Directory.EnumerateFiles(folder).Select(Path.GetFileName).OfType<string>() : [];
    }
}

/// <summary>Valor binário do StartupApproved: primeiro byte ímpar = desligado; depois vem a data em FILETIME.</summary>
public static class StartupApprovedValue
{
    public static bool IsDisabled(RegistryValue? value) =>
        value?.Data is byte[] { Length: > 0 } data && (data[0] & 1) == 1;

    public static byte[] Create(bool enabled, DateTimeOffset now)
    {
        var data = new byte[12];
        data[0] = enabled ? (byte)0x02 : (byte)0x03;
        if (!enabled)
        {
            BitConverter.GetBytes(now.ToFileTime()).CopyTo(data, 4);
        }

        return data;
    }
}
