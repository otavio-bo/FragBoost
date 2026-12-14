using System.Windows;
using FragBoost.App.ViewModels;

namespace FragBoost.App.Views;

public partial class MonitorWindow : Window
{
    public MonitorWindow(MonitorViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
        Closed += (_, _) => viewModel.Dispose();
    }
}
