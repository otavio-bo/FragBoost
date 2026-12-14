using System.Text.Json;

namespace FragBoost.Core.Tweaks;

/// <summary>
/// Valores que um ajuste altera, capturados antes da mudança.
/// Cada chave identifica um valor (por exemplo o caminho completo de um valor do registro);
/// <c>null</c> significa que o valor não existia e deve ser apagado ao reverter.
/// </summary>
public sealed record Snapshot(string TweakId, IReadOnlyDictionary<string, string?> Values)
{
    /// <summary>Id no SQLite; 0 enquanto não foi salvo.</summary>
    public long Id { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public string? Get(string key) => Values.TryGetValue(key, out var value) ? value : null;

    public string ToJson() => SerializeValues(Values);

    public static string SerializeValues(IReadOnlyDictionary<string, string?> values) =>
        JsonSerializer.Serialize(values, JsonOptions);

    public static IReadOnlyDictionary<string, string?> DeserializeValues(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, string?>>(json, JsonOptions)
        ?? new Dictionary<string, string?>();

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };
}
