using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using DataDiffExplorer.Core;

namespace DataDiffExplorer.Desktop;

public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();
    private async void OpenLeft(object? sender, RoutedEventArgs e) => await Open(false);
    private async void OpenRight(object? sender, RoutedEventArgs e) => await Open(true);
    private async Task Open(bool right)
    {
        if (DataContext is not MainWindowViewModel model || !model.CanOpen) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Abrir base DuckDB en modo solo lectura", AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("DuckDB") { Patterns = ["*.duckdb", "*.db"] }]
        });
        if (files.Count == 1 && files[0].TryGetLocalPath() is { } path) await model.OpenAsync(path, right);
    }
    private async void LeftTableChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (DataContext is MainWindowViewModel model && sender is ComboBox { SelectedItem: TableReference table }) await model.SelectTableAsync(table, false);
    }
    private async void RightTableChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (DataContext is MainWindowViewModel model && sender is ComboBox { SelectedItem: TableReference table }) await model.SelectTableAsync(table, true);
    }
    private async void Validate(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel model) await model.ValidateAsync();
    }
}
