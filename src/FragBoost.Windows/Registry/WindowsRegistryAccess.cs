using Microsoft.Win32;

namespace FragBoost.Windows.Registry;

/// <summary>Registro real do Windows, sempre na visão de 64 bits.</summary>
public sealed class WindowsRegistryAccess : IRegistryAccess
{
    public RegistryValue? GetValue(RegistryHive hive, string subKey, string name)
    {
        using var root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        using var key = root.OpenSubKey(subKey, writable: false);
        if (key is null)
        {
            return null;
        }

        var data = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        return data is null ? null : new RegistryValue(data, key.GetValueKind(name));
    }

    public void SetValue(RegistryHive hive, string subKey, string name, object data, RegistryValueKind kind)
    {
        using var root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        using var key = root.CreateSubKey(subKey, writable: true);
        key.SetValue(name, data, kind);
    }

    public IReadOnlyList<string> GetValueNames(RegistryHive hive, string subKey)
    {
        using var root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        using var key = root.OpenSubKey(subKey, writable: false);
        return key?.GetValueNames() ?? [];
    }

    public IReadOnlyList<string> GetSubKeyNames(RegistryHive hive, string subKey)
    {
        using var root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        using var key = root.OpenSubKey(subKey, writable: false);
        return key?.GetSubKeyNames() ?? [];
    }

    public void DeleteValue(RegistryHive hive, string subKey, string name)
    {
        using var root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        using var key = root.OpenSubKey(subKey, writable: true);
        key?.DeleteValue(name, throwOnMissingValue: false);
    }
}
