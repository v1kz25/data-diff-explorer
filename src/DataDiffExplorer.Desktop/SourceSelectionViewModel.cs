using DataDiffExplorer.Core;

namespace DataDiffExplorer.Desktop;

public sealed record FormatChoice(DatasetFormat Format, string Label) { public override string ToString() => Label; }
public sealed record DelimiterChoice(char Value, string Label) { public override string ToString() => Label; }
public sealed class CsvColumnChoice(string name, string type) : ObservableModel
{
    public static IReadOnlyList<string> Types { get; } = ["VARCHAR", "BIGINT", "DOUBLE", "DECIMAL(18,2)", "BOOLEAN", "DATE", "TIMESTAMP", "TIMESTAMPTZ"];
    public string Name { get; } = name;
    public string AccessibleTypeName=>"Tipo CSV de "+DifferenceRow.Format(Name);
    private string selectedType = type;
    public string SelectedType
    {
        get => selectedType;
        set { if (value == null) return; if (!Types.Contains(value)) throw new ArgumentException("Tipo CSV no disponible en esta interfaz."); if (selectedType == value) return; selectedType = value; Notify(); }
    }
}

public sealed class SourceSelectionViewModel(LocalSourceReader reader, string title) : ObservableModel
{
    public IReadOnlyList<FormatChoice> Formats { get; } = [new(DatasetFormat.DuckDb, "DuckDB"), new(DatasetFormat.Sqlite, "SQLite"), new(DatasetFormat.Csv, "CSV"), new(DatasetFormat.Parquet, "Parquet")];
    public IReadOnlyList<DelimiterChoice> Delimiters { get; } = [new(',', "Coma"), new(';', "Punto y coma"), new('\t', "Tabulador"), new('|', "Barra |")];
    public string Title { get; } = title;
    private string pathText = "", nullMarker = "\\N";
    private FormatChoice? format;
    private DelimiterChoice? delimiter;
    private ColumnSchema? selectedKey;
    private DatasetReference? loadedSource;
    private bool csvConfirmed;
    public long Revision { get; private set; }
    public string PathText { get => pathText; set { value ??= ""; if (pathText == value) return; pathText = value; Invalidate(); Notify(); } }
    public FormatChoice Format { get => format ?? Formats[0]; set { if (value == null || Format == value) return; format = value; Invalidate(); Notify(); } }
    public DelimiterChoice Delimiter { get => delimiter ?? Delimiters[0]; set { if (value == null || Delimiter == value) return; delimiter = value; Invalidate(); Notify(); } }
    public string NullMarker { get => nullMarker; set { value ??= ""; if (nullMarker == value) return; nullMarker = value; Invalidate(); Notify(); } }
    public bool IsCsv => Format.Format == DatasetFormat.Csv;
    public bool IsBusy { get; private set; }
    public bool CanLoad => !IsBusy && !string.IsNullOrWhiteSpace(PathText);
    public bool CanConfirmCsv => !IsBusy && IsCsv && CsvColumns.Count > 0;
    public bool HasReliableTypes => CurrentSchema != null && (!IsCsv || csvConfirmed);
    public bool CanSelectKey => !IsBusy && HasReliableTypes;
    public bool IdentityReady => HasReliableTypes && SelectedKey != null;
    public string Status { get; private set; } = "Selecciona formato y archivo local. Solo lectura.";
    public IReadOnlyList<TableReference> Tables { get; private set; } = Array.Empty<TableReference>();
    public IReadOnlyList<ColumnSchema> Columns => CurrentSchema?.Schema.Columns ?? Array.Empty<ColumnSchema>();
    public IReadOnlyList<CsvColumnChoice> CsvColumns { get; private set; } = Array.Empty<CsvColumnChoice>();
    public TableReference? SelectedTable { get; private set; }
    public SourceSchema? CurrentSchema { get; private set; }
    public ColumnSchema? SelectedKey
    {
        get => selectedKey;
        set { if (value != null && !Columns.Contains(value)) throw new ArgumentException("La clave debe elegirse en el esquema cargado."); if (Equals(selectedKey, value)) return; selectedKey = value; ChangedSelection(); RefreshAll(); }
    }

    public async Task LoadAsync()
    {
        if (!CanLoad) return;
        Invalidate(); SetBusy(true); Status = "Abriendo catálogo local…"; Notify(nameof(Status));
        try
        {
            var source = new DatasetReference(PathText, new("file", "data")) { Format = Format.Format, Csv = IsCsv ? new(Delimiter.Value, NullMarker) : null };
            var catalog = await reader.CatalogAsync(source);
            loadedSource = source; Tables = catalog.Tables;
            Status = "Catálogo cargado (máximo 100 tablas). Elige una tabla y después la clave.";
            if (source.Format is DatasetFormat.Csv or DatasetFormat.Parquet)
            {
                SelectedTable = new("file", "data"); ApplySchema(await reader.DescribeAsync(source));
            }
        }
        catch (Exception ex) when (InputError.IsExpected(ex)) { Status = InputError.Message(ex); }
        finally { SetBusy(false); RefreshAll(); }
    }

    public async Task SelectTableAsync(TableReference table)
    {
        if (IsBusy || loadedSource == null || !Tables.Contains(table)) return;
        SetBusy(true); CurrentSchema = null; selectedKey = null; SelectedTable = table; CsvColumns = Array.Empty<CsvColumnChoice>(); ChangedSelection(); RefreshAll();
        try { ApplySchema(await reader.DescribeAsync(loadedSource with { Table = table })); }
        catch (Exception ex) when (InputError.IsExpected(ex)) { Status = InputError.Message(ex); }
        finally { SetBusy(false); RefreshAll(); }
    }

    public async Task ConfirmCsvAsync()
    {
        if (!CanConfirmCsv || loadedSource == null || SelectedTable == null) return;
        SetBusy(true); csvConfirmed = false; selectedKey = null; ChangedSelection();
        try
        {
            var settings = new CsvSettings(Delimiter.Value, NullMarker, CsvColumns.Select(c => new CsvColumn(c.Name, c.SelectedType)).ToArray());
            ApplySchema(await reader.DescribeAsync(loadedSource with { Table = SelectedTable, Csv = settings }));
            Status = "Tipos CSV confirmados por ti. Elige la clave; la validación no certifica todos los valores de las filas.";
        }
        catch (Exception ex) when (InputError.IsExpected(ex)) { Status = InputError.Message(ex); }
        finally { SetBusy(false); RefreshAll(); }
    }

    internal void RestoreProfile(DatasetSchema schema,string key)
    {
        if(IsBusy || schema.Source.Format!=DatasetFormat.DuckDb) throw new ArgumentException("Solo se restaura un perfil DuckDB revalidado.");
        format=Formats.Single(f=>f.Format==DatasetFormat.DuckDb); pathText=schema.Source.Path;
        loadedSource=schema.Source; Tables=[schema.Source.Table]; SelectedTable=schema.Source.Table;
        ApplySchema(new(schema,SchemaConfidence.Native,Array.Empty<string>()));
        selectedKey=schema.Columns.Single(c=>c.Name==key); Status="Fuente y clave reabiertas explícitamente desde el perfil.";
        ChangedSelection(); Refresh(nameof(PathText),nameof(Format)); RefreshAll();
    }
    private void ApplySchema(SourceSchema schema)
    {
        CurrentSchema = schema; selectedKey = null; csvConfirmed = schema.Confidence != SchemaConfidence.UnconfirmedCsvText;
        CsvColumns = IsCsv ? schema.Schema.Columns.Select(c => new CsvColumnChoice(c.Name,
            schema.Schema.Source.Csv?.Columns?.SingleOrDefault(x => x.Name == c.Name)?.Type ?? "VARCHAR")).ToArray() : Array.Empty<CsvColumnChoice>();
        foreach (var column in CsvColumns) column.PropertyChanged += (_, _) =>
        {
            if (!CsvColumns.Contains(column)) return;
            csvConfirmed = false; selectedKey = null; Status = "Tipos CSV modificados: confírmalos antes de elegir la clave."; ChangedSelection(); RefreshAll();
        };
        Status = schema.Warnings.Count > 0 ? string.Join(" ", schema.Warnings) : "Esquema cargado. Selecciona la clave explícitamente.";
        ChangedSelection();
    }
    private void Invalidate()
    {
        loadedSource = null; CurrentSchema = null; SelectedTable = null; selectedKey = null; csvConfirmed = false;
        Tables = Array.Empty<TableReference>(); CsvColumns = Array.Empty<CsvColumnChoice>();
        Status = "Selección modificada. Carga el archivo para validar de nuevo."; ChangedSelection(); RefreshAll();
    }
    private void ChangedSelection() { Revision++; Notify(nameof(Revision)); }
    private void SetBusy(bool value) { IsBusy = value; Refresh(nameof(IsBusy), nameof(CanLoad), nameof(CanSelectKey), nameof(CanConfirmCsv)); }
    private void RefreshAll() => Refresh(nameof(Tables), nameof(Columns), nameof(CsvColumns), nameof(CurrentSchema), nameof(SelectedTable), nameof(SelectedKey),
        nameof(Status), nameof(IsCsv), nameof(HasReliableTypes), nameof(IdentityReady), nameof(CanLoad), nameof(CanSelectKey), nameof(CanConfirmCsv));
}

internal static class InputError
{
    public static bool IsExpected(Exception ex) => ex is IOException or UnauthorizedAccessException or ArgumentException or System.Data.Common.DbException or NotSupportedException;
    public static string Message(Exception ex) => ex switch
    {
        FileNotFoundException when ex.Message.StartsWith("Falta la extensión", StringComparison.Ordinal) => ex.Message,
        FileNotFoundException or DirectoryNotFoundException => "El archivo ya no existe o su carpeta no está disponible. Selecciona otro archivo local.",
        System.Text.DecoderFallbackException => "El CSV no es UTF-8 válido. Revisa su codificación y header.",
        ArgumentException or NotSupportedException => ex.Message.Split('\n')[0],
        UnauthorizedAccessException => "No tienes permiso para leer este archivo.",
        IOException => "No se pudo abrir el archivo: puede estar bloqueado, tener WAL/journal activo o no ser accesible.",
        _ => "No se pudo abrir el archivo con el formato y tipos elegidos. Revisa sus valores; no se han omitido filas."
    };
}
