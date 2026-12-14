using System.Globalization;
using FragBoost.Core.Diagnostics;
using FragBoost.Core.Engine;
using FragBoost.Core.Tweaks;

namespace FragBoost.App.ViewModels;

/// <summary>Textos em PT-BR para enums e datas.</summary>
public static class Texts
{
    public static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static string Risk(RiskLevel risk) => risk switch
    {
        RiskLevel.Baixo => "Risco baixo",
        RiskLevel.Medio => "Risco médio",
        _ => "Risco alto",
    };

    public static string Evidence(Evidence evidence) => evidence switch
    {
        Core.Tweaks.Evidence.Comprovado => "Comprovado",
        Core.Tweaks.Evidence.Situacional => "Situacional",
        _ => "Experimental",
    };

    public static string State(TweakState state) => state switch
    {
        TweakState.Aplicado => "Aplicado",
        TweakState.NaoAplicado => "Não aplicado",
        _ => "Não se aplica a este PC",
    };

    public static string Severity(IssueSeverity severity) => severity switch
    {
        IssueSeverity.Critico => "Crítico",
        IssueSeverity.Importante => "Importante",
        IssueSeverity.Aviso => "Aviso",
        _ => "Informação",
    };

    public static string Date(DateTimeOffset value) => value.ToLocalTime().ToString("dd/MM/yyyy HH:mm", PtBr);

    /// <summary>Mensagem do resultado + aviso do ponto de restauração, quando houver algo a dizer.</summary>
    public static string Result(TweakResult result)
    {
        var text = result.Message;
        if (result.RestorePoint is { Status: not RestorePointStatus.Criado } rp)
        {
            text += " " + rp.Message;
        }

        return text;
    }
}
