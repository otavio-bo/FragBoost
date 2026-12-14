using System.Windows.Controls;
using FragBoost.App.ViewModels;

namespace FragBoost.App.Views.Pages;

public partial class GameBoosterPage : Page
{
    public GameBoosterPage(GameBoosterViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
        Loaded += async (_, _) => await viewModel.LoadAsync();
    }
}
