using Avalonia.Controls;
using Avalonia.Interactivity;

namespace DataDiffExplorer.Desktop;

public partial class MainWindow : Window
{
    private bool closeAllowed, closing;
    public MainWindow() { InitializeComponent(); Closing += OnClosing; }
    private async void Validate(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel model) await model.ValidateAsync();
    }
    private async void Compare(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel { CanCompare: true } model)
        { ReviewTabs.SelectedIndex = 1; await model.CompareAsync(); }
    }
    internal void ShowDifferences() => ReviewTabs.SelectedIndex=1;
    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (closeAllowed) return;
        e.Cancel = true;
        if (closing || DataContext is not MainWindowViewModel model) return;
        closing = true;
        if (await model.TryCloseAsync()) { closeAllowed = true; Close(); }
        else closing = false;
    }
}
