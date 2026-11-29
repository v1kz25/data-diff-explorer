using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace DataDiffExplorer.Desktop;

public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

    private async void OpenDatabase(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel model || !model.CanOpen) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Abrir base DuckDB en modo solo lectura",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("DuckDB") { Patterns = ["*.duckdb", "*.db"] }]
        });
        if (files.Count == 1 && files[0].TryGetLocalPath() is { } path) await model.OpenAsync(path);
    }
}
