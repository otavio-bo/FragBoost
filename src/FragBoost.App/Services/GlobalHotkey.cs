using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace FragBoost.App.Services;

/// <summary>
/// Atalho global do Windows (RegisterHotKey). Não é um hook de teclado: o Windows só avisa quando
/// essa combinação exata é apertada, e nada mais do teclado é lido.
/// </summary>
public sealed partial class GlobalHotkey : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModNoRepeat = 0x4000;
    private const uint VkF9 = 0x78;

    private readonly HwndSource _source;
    private readonly int _id;
    private readonly Action _onPressed;

    private GlobalHotkey(HwndSource source, int id, Action onPressed)
    {
        _source = source;
        _id = id;
        _onPressed = onPressed;
        _source.AddHook(Hook);
    }

    /// <summary>Registra Ctrl+Shift+F9. Devolve null se outro programa já usa a combinação.</summary>
    public static GlobalHotkey? RegisterCtrlShiftF9(Window window, Action onPressed)
    {
        var handle = new WindowInteropHelper(window).EnsureHandle();
        var source = HwndSource.FromHwnd(handle);
        const int id = 0xF9;
        return source is not null && RegisterHotKey(handle, id, ModControl | ModShift | ModNoRepeat, VkF9)
            ? new GlobalHotkey(source, id, onPressed)
            : null;
    }

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && wParam.ToInt32() == _id)
        {
            handled = true;
            _onPressed();
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        _source.RemoveHook(Hook);
        UnregisterHotKey(_source.Handle, _id);
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnregisterHotKey(IntPtr hWnd, int id);
}
