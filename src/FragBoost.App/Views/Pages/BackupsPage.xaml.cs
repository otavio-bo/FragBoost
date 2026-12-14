using System.Windows.Controls;
using FragBoost.App.ViewModels;

namespace FragBoost.App.Views.Pages;

public partial class BackupsPage : Page
{
    public BackupsPage(BackupsViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
        Loaded += async (_, _) => await viewModel.RefreshAsync();
    }
}
