namespace FragBoost.Core.Tweaks;

/// <summary>
/// Ajuste que reduz a segurança do Windows (ex.: Integridade da Memória). A interface pede confirmação dupla
/// mostrando <see cref="SecurityWarning"/>, e o motor recusa aplicar sem essa confirmação.
/// </summary>
public interface ISecurityReducingTweak : ITweak
{
    /// <summary>O risco explicado em linguagem simples (mostrado na segunda confirmação).</summary>
    string SecurityWarning { get; }
}
