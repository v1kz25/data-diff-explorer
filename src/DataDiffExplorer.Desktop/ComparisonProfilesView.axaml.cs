using Avalonia.Controls;
using Avalonia.Interactivity;

namespace DataDiffExplorer.Desktop;

public partial class ComparisonProfilesView : UserControl
{
    public ComparisonProfilesView() => InitializeComponent();
    private async void Save(object? sender,RoutedEventArgs e) { if(DataContext is ComparisonProfilesViewModel model)await model.SaveAsync(); }
    private async void Load(object? sender,RoutedEventArgs e) { if(DataContext is ComparisonProfilesViewModel model)await model.LoadAsync(); }
    private async void Run(object? sender,RoutedEventArgs e)
    {
        if(DataContext is not ComparisonProfilesViewModel {CanRun:true} model)return;
        await model.RunAsync();
        if(model.ReviewReady && TopLevel.GetTopLevel(this) is MainWindow window)window.ShowDifferences();
    }
    private void Cancel(object? sender,RoutedEventArgs e) { if(DataContext is ComparisonProfilesViewModel model)model.Cancel(); }
}
