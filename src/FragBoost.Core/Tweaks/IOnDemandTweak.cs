namespace FragBoost.Core.Tweaks;

/// <summary>
/// Ajuste aplicado sob demanda por outra tela (CS2, Game Booster), com o alvo escolhido na hora:
/// um arquivo de uma conta Steam, uma lista de apps, um processo. Não aparece no catálogo de
/// liga/desliga. Ao desfazer, o motor captura as mesmas chaves que estão no snapshot.
/// </summary>
public interface IOnDemandTweak : ITweak
{
    /// <summary>Lê o valor atual de cada chave (as chaves vêm de um snapshot deste ajuste).</summary>
    Task<Snapshot> CaptureAsync(IReadOnlyCollection<string> keys);
}
