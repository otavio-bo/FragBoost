using System.Windows.Controls;
using FragBoost.App.ViewModels;

namespace FragBoost.App.Views.Pages;

public partial class WindowsTweaksPage : Page
{
    public WindowsTweaksPage(WindowsTweaksViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
        Loaded += async (_, _) => await viewModel.RefreshAsync();
    }
}
