using Microsoft.Win32;

namespace FragBoost.Windows.Registry;

/// <summary>Valor lido do registro: dado e tipo.</summary>
public sealed record RegistryValue(object Data, RegistryValueKind Kind);

/// <summary>
/// Acesso ao registro do Windows. Os ajustes usam esta interface para que os testes rodem
/// sobre um registro em memória, sem tocar no registro real do PC.
/// </summary>
public interface IRegistryAccess
{
    /// <summary>Lê um valor; <c>null</c> se a chave ou o valor não existir.</summary>
    RegistryValue? GetValue(RegistryHive hive, string subKey, string name);

    /// <summary>Grava um valor, criando a chave se necessário.</summary>
    void SetValue(RegistryHive hive, string subKey, string name, object data, RegistryValueKind kind);

    /// <summary>Nomes dos valores de uma chave; lista vazia se a chave não existir.</summary>
    IReadOnlyList<string> GetValueNames(RegistryHive hive, string subKey);

    /// <summary>Nomes das subchaves; lista vazia se a chave não existir.</summary>
    IReadOnlyList<string> GetSubKeyNames(RegistryHive hive, string subKey);

    /// <summary>Apaga um valor. Não faz nada se ele não existir.</summary>
    void DeleteValue(RegistryHive hive, string subKey, string name);
}
