using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;

namespace FragBoost.Windows.Input;

/// <summary>
/// Os 3 números de SPI_GETMOUSE: limiar 1, limiar 2 e aceleração.
/// "Aumentar precisão do ponteiro" ligado = aceleração diferente de 0 (padrão do Windows: 6, 10, 1).
/// </summary>
public sealed record MouseAcceleration(int Threshold1, int Threshold2, int Acceleration)
{
    public static readonly MouseAcceleration Off = new(0, 0, 0);

    public bool Enabled => Acceleration != 0;

    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{Threshold1},{Threshold2},{Acceleration}");

    public static MouseAcceleration Parse(string text)
    {
        var parts = text.Split(',');
        if (parts.Length != 3)
        {
            throw new FormatException($"Valor de mouse inválido: {text}");
        }

        return new MouseAcceleration(
            int.Parse(parts[0], CultureInfo.InvariantCulture),
            int.Parse(parts[1], CultureInfo.InvariantCulture),
            int.Parse(parts[2], CultureInfo.InvariantCulture));
    }
}

public interface IMouseSettings
{
    MouseAcceleration Get();

    /// <summary>Aplica na hora e grava no perfil do usuário (como o Painel de Controle faz).</summary>
    void Set(MouseAcceleration value);
}

public sealed partial class WindowsMouseSettings : IMouseSettings
{
    private const uint SpiGetMouse = 0x0003;
    private const uint SpiSetMouse = 0x0004;
    private const uint SpifUpdateIniFile = 0x01;
    private const uint SpifSendChange = 0x02;

    public MouseAcceleration Get()
    {
        var values = new int[3];
        if (!SystemParametersInfo(SpiGetMouse, 0, values, 0))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        return new MouseAcceleration(values[0], values[1], values[2]);
    }

    public void Set(MouseAcceleration value)
    {
        ArgumentNullException.ThrowIfNull(value);
        int[] values = [value.Threshold1, value.Threshold2, value.Acceleration];
        if (!SystemParametersInfo(SpiSetMouse, 0, values, SpifUpdateIniFile | SpifSendChange))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
    }

    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SystemParametersInfo(uint action, uint param, [In, Out] int[] values, uint winIni);
}
