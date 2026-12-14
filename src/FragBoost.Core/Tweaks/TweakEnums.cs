namespace FragBoost.Core.Tweaks;

/// <summary>Área do app a que o ajuste pertence.</summary>
public enum TweakCategory
{
    Windows,
    Cs2,
    Rede,
    Limpeza,
    GameBooster,
}

/// <summary>Risco do ajuste para o PC ou para a segurança do Windows.</summary>
public enum RiskLevel
{
    Baixo,
    Medio,
    Alto,
}

/// <summary>Nível de evidência de que o ajuste melhora o desempenho.</summary>
public enum Evidence
{
    Comprovado,
    Situacional,
    Experimental,
}

/// <summary>Estado atual do ajuste no PC.</summary>
public enum TweakState
{
    Aplicado,
    NaoAplicado,
    NaoSuportado,
}
