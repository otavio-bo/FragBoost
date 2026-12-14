using FragBoost.Windows.Registry;
using Microsoft.Win32;

namespace FragBoost.Tests.Fakes;

/// <summary>Registro em memória para testes: nada toca no registro real do PC.</summary>
public sealed class InMemoryRegistry : IRegistryAccess
{
    private readonly Dictionary<(RegistryHive Hive, string SubKey, string Name), RegistryValue> _values = new(new KeyComparer());

    public int WriteCount { get; private set; }

    public RegistryValue? GetValue(RegistryHive hive, string subKey, string name) =>
        _values.TryGetValue((hive, subKey, name), out var value) ? value : null;

    public void SetValue(RegistryHive hive, string subKey, string name, object data, RegistryValueKind kind)
    {
        WriteCount++;
        _values[(hive, subKey, name)] = new RegistryValue(data, kind);
    }

    public IReadOnlyList<string> GetValueNames(RegistryHive hive, string subKey) =>
        _values.Keys
            .Where(k => k.Hive == hive && string.Equals(k.SubKey, subKey, StringComparison.OrdinalIgnoreCase))
            .Select(k => k.Name)
            .ToList();

    public IReadOnlyList<string> GetSubKeyNames(RegistryHive hive, string subKey)
    {
        var prefix = subKey.TrimEnd('\\') + "\\";
        return _values.Keys
            .Where(k => k.Hive == hive && k.SubKey.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(k => k.SubKey[prefix.Length..].Split('\\')[0])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public void DeleteValue(RegistryHive hive, string subKey, string name)
    {
        WriteCount++;
        _values.Remove((hive, subKey, name));
    }

    /// <summary>O registro do Windows ignora maiúsculas e minúsculas em chaves e nomes.</summary>
    private sealed class KeyComparer : IEqualityComparer<(RegistryHive Hive, string SubKey, string Name)>
    {
        public bool Equals((RegistryHive Hive, string SubKey, string Name) x, (RegistryHive Hive, string SubKey, string Name) y) =>
            x.Hive == y.Hive
            && string.Equals(x.SubKey, y.SubKey, StringComparison.OrdinalIgnoreCase)
            && string.Equals(x.Name, y.Name, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((RegistryHive Hive, string SubKey, string Name) obj) =>
            HashCode.Combine(obj.Hive, obj.SubKey.ToUpperInvariant(), obj.Name.ToUpperInvariant());
    }
}
