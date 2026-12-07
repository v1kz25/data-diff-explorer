using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Input;

namespace DataDiffExplorer.Desktop;

public partial class DiffReviewView : UserControl
{
    public DiffReviewView() => InitializeComponent();
    private async void Next(object? sender, RoutedEventArgs e) { if (DataContext is DiffReviewViewModel model) await model.NextAsync(); }
    private async void Previous(object? sender, RoutedEventArgs e) { if (DataContext is DiffReviewViewModel model) await model.PreviousAsync(); }
    private void Cancel(object? sender, RoutedEventArgs e) { if (DataContext is DiffReviewViewModel model) model.Cancel(); }
    private async void Export(object? sender, RoutedEventArgs e) { if (DataContext is DiffReviewViewModel model) await model.ExportAsync(); }
    private async void ApplyFilter(object? sender, RoutedEventArgs e) { if(DataContext is DiffReviewViewModel model) await model.ApplyFilterAsync(); }
    private async void ResetFilter(object? sender, RoutedEventArgs e) { if(DataContext is DiffReviewViewModel model) await model.ResetFilterAsync(); }
    private async void SearchKeyDown(object? sender, KeyEventArgs e)
    {
        if(e.Key==Key.Enter && DataContext is DiffReviewViewModel {CanFilter:true} model) { e.Handled=true; await model.ApplyFilterAsync(); }
    }
}
