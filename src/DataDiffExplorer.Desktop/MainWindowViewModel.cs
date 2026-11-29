using System.ComponentModel;
using System.Runtime.CompilerServices;
using DataDiffExplorer.Core;

namespace DataDiffExplorer.Desktop;

public sealed class MainWindowViewModel(ILocalDatabaseReader reader) : INotifyPropertyChanged
{
    private readonly SchemaComparisonService schemas = new();
    private string status = "Abre dos bases locales y selecciona sus tablas y claves explícitamente.";
    private string? leftPath, rightPath;
    private DatasetSchema? leftSchema, rightSchema;
    private bool isBusy;
    private ColumnSchema? leftKey, rightKey;
    public string Status { get => status; private set { status = value; Changed(); } }
    public IReadOnlyList<TableReference> LeftTables { get; private set; } = Array.Empty<TableReference>();
    public IReadOnlyList<TableReference> RightTables { get; private set; } = Array.Empty<TableReference>();
    public IReadOnlyList<ColumnSchema> LeftColumns => leftSchema?.Columns ?? Array.Empty<ColumnSchema>();
    public IReadOnlyList<ColumnSchema> RightColumns => rightSchema?.Columns ?? Array.Empty<ColumnSchema>();
    public IReadOnlyList<string> Changes { get; private set; } = Array.Empty<string>();
    public string LeftFile { get; private set; } = "Sin base seleccionada";
    public string RightFile { get; private set; } = "Sin base seleccionada";
    public ColumnSchema? LeftKey { get => leftKey; set { leftKey = value; ResetResult(); Changed(); } }
    public ColumnSchema? RightKey { get => rightKey; set { rightKey = value; ResetResult(); Changed(); } }
    public bool CanOpen => !isBusy;
    public bool CanValidate => !isBusy && leftSchema != null && rightSchema != null && LeftKey != null && RightKey != null;
    public event PropertyChangedEventHandler? PropertyChanged;

    public async Task OpenAsync(string path, bool right = false)
    {
        if (isBusy) return;
        SetBusy(true); ResetResult();
        if (right) { rightSchema = null; rightKey = null; rightPath = null; RightTables = Array.Empty<TableReference>(); RightFile = "Sin base seleccionada"; }
        else { leftSchema = null; leftKey = null; leftPath = null; LeftTables = Array.Empty<TableReference>(); LeftFile = "Sin base seleccionada"; }
        RefreshSides(); Status = "Abriendo catálogo en modo solo lectura…";
        try
        {
            var overview = await reader.InspectAsync(path);
            if (right) { rightPath = path; RightFile = overview.FileName; RightTables = overview.Tables; }
            else { leftPath = path; LeftFile = overview.FileName; LeftTables = overview.Tables; }
            RefreshSides();
            Status = overview.FileName + " · solo lectura · selecciona una tabla (catálogo limitado a 100).";
        }
        catch (FileNotFoundException) { Status = "El archivo ya no existe. Selecciona otra base local."; }
        catch (Exception ex) when (IsInputError(ex)) { Status = "No se pudo abrir la base en modo solo lectura. Comprueba formato, permisos y bloqueos."; }
        finally { SetBusy(false); }
    }

    public async Task SelectTableAsync(TableReference table, bool right)
    {
        if (isBusy) return;
        var path = right ? rightPath : leftPath;
        if (path == null) return;
        SetBusy(true); ResetResult();
        if (right) { rightSchema = null; rightKey = null; } else { leftSchema = null; leftKey = null; }
        RefreshSides();
        try
        {
            var schema = await schemas.ReadSchemaAsync(new(path, table));
            if (right) rightSchema = schema; else leftSchema = schema;
            RefreshSides(); Status = "Tipos cargados. Selecciona una columna clave por lado, sin inferencia automática.";
        }
        catch (Exception ex) when (IsInputError(ex)) { Status = "No se pudo leer el esquema. Selecciona una tabla física válida y vuelve a intentarlo."; }
        finally { SetBusy(false); }
    }

    public async Task ValidateAsync()
    {
        if (!CanValidate) return;
        SetBusy(true); ResetResult(); Status = "Validando esquema y unicidad de las claves…";
        try
        {
            var report = SchemaComparisonService.Compare(leftSchema!, rightSchema!);
            Changes = report.Changes.Select(c => $"{Label(c.Kind)}: {c.Column} · {c.Before ?? "—"} → {c.After ?? "—"}")
                .Concat(report.OrderChanged ? ["Orden distinto: columnas emparejadas por nombre."] : Array.Empty<string>()).ToArray();
            Changed(nameof(Changes));
            var quality = await schemas.ValidateKeysAsync(leftSchema!, rightSchema!, new(LeftKey!.Name, RightKey!.Name));
            Status = quality.IsValid ? (report.Changes.Count == 0
                ? "Claves únicas y completas. Esquemas compatibles; diff de filas aún no implementado."
                : $"Claves únicas y completas; {report.Changes.Count} cambios de esquema requieren revisión antes de comparar filas.")
                : $"ADVERTENCIA: claves ambiguas. Izquierda: {quality.Left.MissingRows} ausentes, {quality.Left.DuplicateGroups} grupos duplicados; derecha: {quality.Right.MissingRows} ausentes, {quality.Right.DuplicateGroups} grupos duplicados. Comparación de filas bloqueada.";
        }
        catch (ArgumentException ex) { Status = ex.Message; }
        catch (Exception ex) when (IsInputError(ex)) { Status = "La validación falló. Comprueba que las fuentes siguen disponibles y no han cambiado."; }
        finally { SetBusy(false); }
    }

    private static bool IsInputError(Exception ex) => ex is IOException or UnauthorizedAccessException or ArgumentException or System.Data.Common.DbException;
    private static string Label(SchemaChangeKind kind) => kind switch
    {
        SchemaChangeKind.Added => "Añadida", SchemaChangeKind.Removed => "Eliminada",
        SchemaChangeKind.TypeChanged => "Tipo distinto", SchemaChangeKind.NullabilityChanged => "Nulabilidad distinta",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
    private void SetBusy(bool value) { isBusy = value; Changed(nameof(CanOpen)); Changed(nameof(CanValidate)); }
    private void ResetResult() { Changes = Array.Empty<string>(); Changed(nameof(Changes)); Changed(nameof(CanValidate)); }
    private void RefreshSides()
    {
        foreach (var name in new[] { nameof(LeftTables), nameof(RightTables), nameof(LeftColumns), nameof(RightColumns), nameof(LeftKey), nameof(RightKey), nameof(LeftFile), nameof(RightFile), nameof(CanValidate) }) Changed(name);
    }
    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
