using System.Runtime.InteropServices;

namespace FragBoost.Windows.Display;

/// <summary>Efeitos da janela "Opções de desempenho" do Windows que o ajuste desliga.</summary>
public enum VisualEffect
{
    AnimacoesNasJanelas,
    AnimarAoMinimizar,
    AnimacaoDosMenus,
    AnimacaoDasCaixasDeListagem,
    RolagemSuaveDasListas,
    AnimacaoDasDicas,
    EsmaecerItensSelecionados,
    SombraDoCursor,
    SombraDasJanelas,
    ConteudoAoArrastar,
}

/// <summary>Lê e grava os efeitos visuais do usuário. Nos testes, um fake em memória.</summary>
public interface IVisualEffects
{
    bool IsEnabled(VisualEffect effect);

    void SetEnabled(VisualEffect effect, bool enabled);
}

/// <summary>Efeitos via SystemParametersInfo, gravados no perfil do usuário (como faz a janela do Windows).</summary>
public sealed partial class WindowsVisualEffects : IVisualEffects
{
    private const uint SpifUpdateIniFile = 0x01;
    private const uint SpifSendChange = 0x02;

    private const uint SpiGetAnimation = 0x0048;
    private const uint SpiSetAnimation = 0x0049;
    private const uint SpiGetDragFullWindows = 0x0026;
    private const uint SpiSetDragFullWindows = 0x0025;

    /// <summary>Pares GET/SET que recebem um BOOL (o SET recebe o valor no próprio ponteiro).</summary>
    private static readonly Dictionary<VisualEffect, (uint Get, uint Set)> BoolParameters = new()
    {
        [VisualEffect.AnimacoesNasJanelas] = (0x1042, 0x1043),          // SPI_GET/SETCLIENTAREAANIMATION
        [VisualEffect.AnimacaoDosMenus] = (0x1002, 0x1003),             // SPI_GET/SETMENUANIMATION
        [VisualEffect.AnimacaoDasCaixasDeListagem] = (0x1004, 0x1005),  // SPI_GET/SETCOMBOBOXANIMATION
        [VisualEffect.RolagemSuaveDasListas] = (0x1006, 0x1007),        // SPI_GET/SETLISTBOXSMOOTHSCROLLING
        [VisualEffect.AnimacaoDasDicas] = (0x1016, 0x1017),             // SPI_GET/SETTOOLTIPANIMATION
        [VisualEffect.EsmaecerItensSelecionados] = (0x1014, 0x1015),    // SPI_GET/SETSELECTIONFADE
        [VisualEffect.SombraDoCursor] = (0x101A, 0x101B),               // SPI_GET/SETCURSORSHADOW
        [VisualEffect.SombraDasJanelas] = (0x1024, 0x1025),             // SPI_GET/SETDROPSHADOW
    };

    public unsafe bool IsEnabled(VisualEffect effect)
    {
        switch (effect)
        {
            case VisualEffect.AnimarAoMinimizar:
            {
                var info = new AnimationInfo { CbSize = (uint)sizeof(AnimationInfo) };
                Check(SystemParametersInfoW(SpiGetAnimation, info.CbSize, &info, 0));
                return info.MinAnimate != 0;
            }

            case VisualEffect.ConteudoAoArrastar:
            {
                int value = 0;
                Check(SystemParametersInfoW(SpiGetDragFullWindows, 0, &value, 0));
                return value != 0;
            }

            default:
            {
                int value = 0;
                Check(SystemParametersInfoW(BoolParameters[effect].Get, 0, &value, 0));
                return value != 0;
            }
        }
    }

    public unsafe void SetEnabled(VisualEffect effect, bool enabled)
    {
        const uint flags = SpifUpdateIniFile | SpifSendChange;
        switch (effect)
        {
            case VisualEffect.AnimarAoMinimizar:
            {
                var info = new AnimationInfo { CbSize = (uint)sizeof(AnimationInfo), MinAnimate = enabled ? 1 : 0 };
                Check(SystemParametersInfoW(SpiSetAnimation, info.CbSize, &info, flags));
                break;
            }

            case VisualEffect.ConteudoAoArrastar:
                Check(SystemParametersInfoW(SpiSetDragFullWindows, enabled ? 1u : 0u, null, flags));
                break;

            default:
                Check(SystemParametersInfoW(BoolParameters[effect].Set, 0, (void*)(enabled ? 1 : 0), flags));
                break;
        }
    }

    private static void Check(bool ok)
    {
        if (!ok)
        {
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastPInvokeError());
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AnimationInfo
    {
        public uint CbSize;
        public int MinAnimate;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool SystemParametersInfoW(uint action, uint uiParam, void* pvParam, uint winIni);
}
