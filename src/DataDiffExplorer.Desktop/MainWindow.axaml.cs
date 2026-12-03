using Avalonia.Controls;
using Avalonia.Interactivity;

namespace DataDiffExplorer.Desktop;

public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();
    private async void Validate(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel model) await model.ValidateAsync();
    }
}
