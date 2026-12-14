using System.Windows.Controls;
using FragBoost.App.ViewModels;

namespace FragBoost.App.Views.Pages;

public partial class Cs2Page : Page
{
    public Cs2Page(Cs2ViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
        Loaded += async (_, _) => await viewModel.LoadAsync();
    }
}
