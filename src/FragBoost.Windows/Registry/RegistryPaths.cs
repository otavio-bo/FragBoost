using Microsoft.Win32;

namespace FragBoost.Windows.Registry;

public static class RegistryPaths
{
    public static string HiveName(RegistryHive hive) => hive switch
    {
        RegistryHive.CurrentUser => "HKCU",
        RegistryHive.LocalMachine => "HKLM",
        RegistryHive.ClassesRoot => "HKCR",
        RegistryHive.Users => "HKU",
        RegistryHive.CurrentConfig => "HKCC",
        _ => hive.ToString(),
    };

    /// <summary>Separa "HKLM\Chave\Sub\Valor" em hive, chave e nome do valor. Null se o formato não for esse.</summary>
    public static (RegistryHive Hive, string SubKey, string Name)? Parse(string path)
    {
        var first = path.IndexOf('\\', StringComparison.Ordinal);
        var last = path.LastIndexOf('\\');
        if (first <= 0 || last <= first)
        {
            return null;
        }

        RegistryHive? hive = path[..first] switch
        {
            "HKCU" => RegistryHive.CurrentUser,
            "HKLM" => RegistryHive.LocalMachine,
            "HKCR" => RegistryHive.ClassesRoot,
            "HKU" => RegistryHive.Users,
            "HKCC" => RegistryHive.CurrentConfig,
            _ => null,
        };
        return hive is { } h ? (h, path[(first + 1)..last], path[(last + 1)..]) : null;
    }
}
