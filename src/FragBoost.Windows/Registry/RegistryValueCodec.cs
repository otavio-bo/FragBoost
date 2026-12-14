using System.Globalization;
using System.Text.Json;
using Microsoft.Win32;

namespace FragBoost.Windows.Registry;

/// <summary>
/// Converte um valor do registro em texto para o snapshot (formato "Tipo:dado") e de volta,
/// preservando o tipo original para que a reversão seja exata.
/// </summary>
public static class RegistryValueCodec
{
    public static string? Encode(RegistryValue? value)
    {
        if (value is null)
        {
            return null;
        }

        var data = value.Kind switch
        {
            RegistryValueKind.DWord => Convert.ToInt32(value.Data, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
            RegistryValueKind.QWord => Convert.ToInt64(value.Data, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
            RegistryValueKind.String or RegistryValueKind.ExpandString => (string)value.Data,
            RegistryValueKind.MultiString => JsonSerializer.Serialize((string[])value.Data),
            RegistryValueKind.Binary => Convert.ToBase64String((byte[])value.Data),
            _ => throw new NotSupportedException($"Tipo de valor do registro não suportado: {value.Kind}"),
        };
        return $"{value.Kind}:{data}";
    }

    public static RegistryValue? Decode(string? encoded)
    {
        if (encoded is null)
        {
            return null;
        }

        var separator = encoded.IndexOf(':', StringComparison.Ordinal);
        if (separator <= 0 || !Enum.TryParse<RegistryValueKind>(encoded[..separator], out var kind))
        {
            throw new FormatException($"Valor de snapshot inválido: {encoded}");
        }

        var text = encoded[(separator + 1)..];
        object data = kind switch
        {
            RegistryValueKind.DWord => int.Parse(text, CultureInfo.InvariantCulture),
            RegistryValueKind.QWord => long.Parse(text, CultureInfo.InvariantCulture),
            RegistryValueKind.String or RegistryValueKind.ExpandString => text,
            RegistryValueKind.MultiString => JsonSerializer.Deserialize<string[]>(text) ?? [],
            RegistryValueKind.Binary => Convert.FromBase64String(text),
            _ => throw new NotSupportedException($"Tipo de valor do registro não suportado: {kind}"),
        };
        return new RegistryValue(data, kind);
    }
}
