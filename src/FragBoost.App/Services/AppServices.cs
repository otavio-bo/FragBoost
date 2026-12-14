using System.Diagnostics;
using System.Windows;
using Wpf.Ui.Controls;
using TextBlock = System.Windows.Controls.TextBlock;

namespace FragBoost.App.Services;

/// <summary>Confirmações e avisos. Interface para os ViewModels poderem ser testados sem janelas.</summary>
public interface IDialogService
{
    Task<bool> ConfirmAsync(string title, string message, string confirmText);
}

public sealed class WpfUiDialogService : IDialogService
{
    public async Task<bool> ConfirmAsync(string title, string message, string confirmText)
    {
        var box = new Wpf.Ui.Controls.MessageBox
        {
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 460 },
            PrimaryButtonText = confirmText,
            CloseButtonText = "Cancelar",
            Owner = Application.Current?.MainWindow,
        };
        return await box.ShowDialogAsync() == Wpf.Ui.Controls.MessageBoxResult.Primary;
    }
}

/// <summary>Navegação entre telas a partir dos ViewModels.</summary>
public interface IAppNavigator
{
    void Navigate(Type pageType);
}

public sealed class AppNavigator : IAppNavigator
{
    public NavigationView? View { get; set; }

    public void Navigate(Type pageType) => View?.Navigate(pageType);
}

public static class LinkOpener
{
    /// <summary>
    /// Abre um link no navegador padrão SEM privilégio de administrador: o FragBoost roda elevado,
    /// então o pedido passa pelo Explorer, que abre o navegador como usuário comum.
    /// </summary>
    public static void Open(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            return;
        }

        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{uri.AbsoluteUri}\"") { UseShellExecute = false });
    }
}
