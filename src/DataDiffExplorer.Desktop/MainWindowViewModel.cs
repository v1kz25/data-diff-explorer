using System.ComponentModel;
using System.Runtime.CompilerServices;
using DataDiffExplorer.Core;

namespace DataDiffExplorer.Desktop;

public sealed class MainWindowViewModel(ILocalDatabaseReader reader) : INotifyPropertyChanged
{
    private string status = "Selecciona una base DuckDB local para consultar sus tablas en modo solo lectura.";
    private IReadOnlyList<string> tables = Array.Empty<string>();
    private bool isBusy;
    public string Status { get => status; private set { status = value; Changed(); } }
    public IReadOnlyList<string> Tables { get => tables; private set { tables = value; Changed(); } }
    public bool CanOpen => !isBusy;
    public event PropertyChangedEventHandler? PropertyChanged;

    public async Task OpenAsync(string path)
    {
        if (isBusy) return;
        isBusy = true; Changed(nameof(CanOpen));
        Tables = Array.Empty<string>();
        Status = "Abriendo en modo solo lectura…";
        try
        {
            var overview = await reader.InspectAsync(path);
            Tables = overview.Tables;
            Status = overview.FileName + (overview.Tables.Count == 0 ? " · sin tablas" : " · solo lectura");
        }
        catch (FileNotFoundException) { Status = "El archivo ya no existe. Selecciona otra base local."; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Data.Common.DbException)
        {
            Status = "No se pudo abrir la base en modo solo lectura. Comprueba el formato y que no esté bloqueada por otro proceso.";
        }
        finally { isBusy = false; Changed(nameof(CanOpen)); }
    }

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
