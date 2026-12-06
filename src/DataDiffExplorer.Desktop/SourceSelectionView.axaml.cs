using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using DataDiffExplorer.Core;

namespace DataDiffExplorer.Desktop;

public partial class SourceSelectionView : UserControl
{
    private bool picking;
    public SourceSelectionView() => InitializeComponent();
    private async void LoadSource(object? sender, RoutedEventArgs e) { if (DataContext is SourceSelectionViewModel model) await model.LoadAsync(); }
    private async void ConfirmCsv(object? sender, RoutedEventArgs e) { if (DataContext is SourceSelectionViewModel model) await model.ConfirmCsvAsync(); }
    private async void TableChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (DataContext is SourceSelectionViewModel model && sender is ComboBox { SelectedItem: TableReference table } && model.SelectedTable != table)
            await model.SelectTableAsync(table);
    }
    private async void BrowseSource(object? sender, RoutedEventArgs e)
    {
        if (picking || DataContext is not SourceSelectionViewModel model || TopLevel.GetTopLevel(this) is not { } top) return;
        picking = true;
        try
        {
            var patterns = model.Format.Format switch { DatasetFormat.Csv => new[] { "*.csv" }, DatasetFormat.Parquet => ["*.parquet"], DatasetFormat.Sqlite => ["*.sqlite", "*.sqlite3", "*.db"], _ => ["*.duckdb", "*.db"] };
            var files = await top.StorageProvider.OpenFilePickerAsync(new() { Title = "Abrir archivo local en modo solo lectura", AllowMultiple = false, FileTypeFilter = [new(model.Format.Label) { Patterns = patterns }] });
            if (files.Count == 1 && files[0].TryGetLocalPath() is { } path) { model.PathText = path; await model.LoadAsync(); }
        }
        finally { picking = false; }
    }
}
