using Avalonia.Controls;
using Avalonia.Interactivity;

namespace DataDiffExplorer.Desktop;

public partial class DiffReviewView : UserControl
{
    public DiffReviewView() => InitializeComponent();
    private async void Next(object? sender, RoutedEventArgs e) { if (DataContext is DiffReviewViewModel model) await model.NextAsync(); }
    private async void Previous(object? sender, RoutedEventArgs e) { if (DataContext is DiffReviewViewModel model) await model.PreviousAsync(); }
    private void Cancel(object? sender, RoutedEventArgs e) { if (DataContext is DiffReviewViewModel model) model.Cancel(); }
    private async void Export(object? sender, RoutedEventArgs e) { if (DataContext is DiffReviewViewModel model) await model.ExportAsync(); }
}
