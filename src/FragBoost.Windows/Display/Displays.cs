using System.Globalization;
using System.Runtime.InteropServices;

namespace FragBoost.Windows.Display;

/// <summary>Modo de vídeo: resolução, profundidade de cor e taxa de atualização.</summary>
public sealed record DisplayMode(int Width, int Height, int BitsPerPixel, int RefreshHz)
{
    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{Width}x{Height}x{BitsPerPixel}@{RefreshHz}");

    public static DisplayMode Parse(string text)
    {
        var at = text.Split('@');
        var dims = at[0].Split('x');
        if (at.Length != 2 || dims.Length != 3)
        {
            throw new FormatException($"Modo de vídeo inválido: {text}");
        }

        return new DisplayMode(
            int.Parse(dims[0], CultureInfo.InvariantCulture),
            int.Parse(dims[1], CultureInfo.InvariantCulture),
            int.Parse(dims[2], CultureInfo.InvariantCulture),
            int.Parse(at[1], CultureInfo.InvariantCulture));
    }
}

/// <summary>Um monitor ligado à área de trabalho.</summary>
/// <param name="MaxRefreshHz">Maior taxa suportada na resolução e profundidade de cor atuais.</param>
public sealed record DisplayOutput(string DeviceName, string FriendlyName, DisplayMode Current, int MaxRefreshHz);

public interface IDisplayService
{
    IReadOnlyList<DisplayOutput> GetDisplays();

    /// <summary>Troca o modo de vídeo e grava como padrão. Devolve false se o Windows recusar.</summary>
    bool SetMode(string deviceName, DisplayMode mode);
}

/// <summary>Monitores via EnumDisplayDevices / EnumDisplaySettings / ChangeDisplaySettingsEx.</summary>
public sealed class WindowsDisplayService : IDisplayService
{
    private const int EnumCurrentSettings = -1;
    private const uint AttachedToDesktop = 0x1;
    private const uint DmBitsPerPel = 0x40000;
    private const uint DmPelsWidth = 0x80000;
    private const uint DmPelsHeight = 0x100000;
    private const uint DmDisplayFrequency = 0x400000;
    private const uint DmInterlaced = 0x2;
    private const uint CdsUpdateRegistry = 0x1;
    private const uint CdsTest = 0x2;
    private const int DispChangeSuccessful = 0;

    public IReadOnlyList<DisplayOutput> GetDisplays()
    {
        var result = new List<DisplayOutput>();
        for (uint i = 0; ; i++)
        {
            var adapter = NewDisplayDevice();
            if (!EnumDisplayDevices(null, i, ref adapter, 0))
            {
                break;
            }

            if ((adapter.StateFlags & AttachedToDesktop) == 0)
            {
                continue;
            }

            var current = NewDevMode();
            if (!EnumDisplaySettings(adapter.DeviceName, EnumCurrentSettings, ref current))
            {
                continue;
            }

            var mode = ToMode(current);
            var max = mode.RefreshHz;
            var candidate = NewDevMode();
            for (var m = 0; EnumDisplaySettings(adapter.DeviceName, m, ref candidate); m++)
            {
                if (candidate.dmPelsWidth == current.dmPelsWidth
                    && candidate.dmPelsHeight == current.dmPelsHeight
                    && candidate.dmBitsPerPel == current.dmBitsPerPel
                    && (candidate.dmDisplayFlags & DmInterlaced) == 0)
                {
                    max = Math.Max(max, (int)candidate.dmDisplayFrequency);
                }

                candidate = NewDevMode();
            }

            var monitor = NewDisplayDevice();
            var friendly = EnumDisplayDevices(adapter.DeviceName, 0, ref monitor, 0) && !string.IsNullOrWhiteSpace(monitor.DeviceString)
                ? monitor.DeviceString
                : adapter.DeviceString;

            result.Add(new DisplayOutput(adapter.DeviceName, friendly, mode, max));
        }

        return result;
    }

    public bool SetMode(string deviceName, DisplayMode mode)
    {
        var dm = NewDevMode();
        if (!EnumDisplaySettings(deviceName, EnumCurrentSettings, ref dm))
        {
            return false;
        }

        dm.dmPelsWidth = (uint)mode.Width;
        dm.dmPelsHeight = (uint)mode.Height;
        dm.dmBitsPerPel = (uint)mode.BitsPerPixel;
        dm.dmDisplayFrequency = (uint)mode.RefreshHz;
        dm.dmFields = DmPelsWidth | DmPelsHeight | DmBitsPerPel | DmDisplayFrequency;

        if (ChangeDisplaySettingsEx(deviceName, ref dm, IntPtr.Zero, CdsTest, IntPtr.Zero) != DispChangeSuccessful)
        {
            return false;
        }

        return ChangeDisplaySettingsEx(deviceName, ref dm, IntPtr.Zero, CdsUpdateRegistry, IntPtr.Zero) == DispChangeSuccessful;
    }

    private static DisplayMode ToMode(DevMode dm) =>
        new((int)dm.dmPelsWidth, (int)dm.dmPelsHeight, (int)dm.dmBitsPerPel, (int)dm.dmDisplayFrequency);

    private static DevMode NewDevMode() => new() { dmSize = (ushort)Marshal.SizeOf<DevMode>() };

    private static DisplayDevice NewDisplayDevice() => new() { cb = Marshal.SizeOf<DisplayDevice>() };

#pragma warning disable SA1307, SA1310, IDE1006 // nomes iguais aos da API do Windows
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public uint StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public ushort dmSpecVersion;
        public ushort dmDriverVersion;
        public ushort dmSize;
        public ushort dmDriverExtra;
        public uint dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public uint dmDisplayOrientation;
        public uint dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public ushort dmLogPixels;
        public uint dmBitsPerPel;
        public uint dmPelsWidth;
        public uint dmPelsHeight;
        public uint dmDisplayFlags;
        public uint dmDisplayFrequency;
        public uint dmICMMethod;
        public uint dmICMIntent;
        public uint dmMediaType;
        public uint dmDitherType;
        public uint dmReserved1;
        public uint dmReserved2;
        public uint dmPanningWidth;
        public uint dmPanningHeight;
    }
#pragma warning restore SA1307, SA1310, IDE1006

#pragma warning disable SYSLIB1054 // structs com strings precisam do marshalling clássico
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevices(string? lpDevice, uint iDevNum, ref DisplayDevice lpDisplayDevice, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string lpszDeviceName, int iModeNum, ref DevMode lpDevMode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ChangeDisplaySettingsEx(string lpszDeviceName, ref DevMode lpDevMode, IntPtr hwnd, uint dwflags, IntPtr lParam);
#pragma warning restore SYSLIB1054
}
