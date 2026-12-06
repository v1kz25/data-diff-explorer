using System.Globalization;
using DataDiffExplorer.Core;

namespace DataDiffExplorer.Desktop;

public sealed record DifferenceRow(RowDifference Difference)
{
    public override string ToString() => $"{Category} · clave {Key}";
    public string Category => Difference.Kind switch { RowChangeKind.Added => "Añadida", RowChangeKind.Removed => "Eliminada", RowChangeKind.Modified => "Modificada", _ => "Desconocida" };
    public string Key => Preview(Format(Difference.Key));
    public string Before => Preview(Snapshot(Difference.Before));
    public string After => Preview(Snapshot(Difference.After));
    public string Details => $"Clave: {Format(Difference.Key)}\nAntes:\n{Snapshot(Difference.Before)}\nDespués:\n{Snapshot(Difference.After)}";
    private static string Snapshot(IReadOnlyDictionary<string, object?>? values) => values == null ? "(fila ausente)" :
        string.Join("\n", values.Select(v => $"{Format(v.Key)}: {Format(v.Value)}"));
    private static string Preview(string value) => value.Length <= 240 ? value : value[..240] + "… [vista abreviada; selecciona la fila]";
    public static string Format(object? value) => value switch
    {
        null => "NULL",
        byte[] bytes => "BLOB base64: " + Convert.ToBase64String(bytes),
        DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        string text => "\"" + string.Concat(text.Select(c => c switch
        {
            '"' => "\\\"", '\\' => "\\\\", '\n' => "\\n", '\r' => "\\r", '\t' => "\\t",
            _ when char.IsControl(c) || c is '\u2028' or '\u2029' or >= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069' => "\\u" + ((int)c).ToString("X4", CultureInfo.InvariantCulture),
            _ => c.ToString()
        })) + "\"",
        DateTime date => date.ToString("O", CultureInfo.InvariantCulture),
        DateTimeOffset date => date.ToString("O", CultureInfo.InvariantCulture),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "(valor desconocido)"
    };
}

public sealed record CategoryFilterOption(string Label, RowChangeKind? Kind) { public override string ToString()=>Label; }
public sealed record ColumnFilterOption(string? Name) { public override string ToString()=>Name==null ? "Todas / ninguna" : DifferenceRow.Format(Name); }

/// <summary>Retains one bounded page. Source changes discard the result and queue workspace cleanup.</summary>
public sealed class DiffReviewViewModel : ObservableModel, IAsyncDisposable
{
    public const int PageSize = 50;
    private RowDiffSession? session;
    private DiffCursor? next;
    private CancellationTokenSource? cancellation;
    private Task active = Task.CompletedTask, cleanup = Task.CompletedTask;
    private long revision;
    private bool closed;
    private DifferenceRow? selectedRow;
    private string exportPath = "";
    private DiffFilter appliedFilter=new();
    private long firstFilteredPosition;
    private CategoryFilterOption category=Categories[0];
    private ColumnFilterOption changedColumn=new(null),textColumn=new(null);
    private string searchText="";
    public static IReadOnlyList<CategoryFilterOption> Categories { get; }=[new("Todas las categorías",null),new("Añadidas",RowChangeKind.Added),new("Eliminadas",RowChangeKind.Removed),new("Modificadas",RowChangeKind.Modified)];
    public IReadOnlyList<ColumnFilterOption> ChangedColumns { get; private set; }=[new(null)];
    public IReadOnlyList<ColumnFilterOption> TextColumns { get; private set; }=[new(null)];
    public CategoryFilterOption Category { get=>category; set {category=value ?? Categories[0]; FilterChanged();} }
    public ColumnFilterOption ChangedColumn { get=>changedColumn; set {changedColumn=value ?? new(null); FilterChanged();} }
    public ColumnFilterOption TextColumn { get=>textColumn; set {textColumn=value ?? new(null); FilterChanged();} }
    public string SearchText { get=>searchText; set {searchText=value ?? ""; FilterChanged();} }
    private DiffFilter DraftFilter()=>new(Category.Kind,ChangedColumn.Name,TextColumn.Name,SearchText);
    public bool CanFilter=>!closed && !IsBusy && session!=null;
    public DiffSummary? FilteredSummary { get; private set; }
    public string FilteredCounts=>FilteredSummary is {} s ? $"Filtro aplicado: {s.Added} añadidas · {s.Removed} eliminadas · {s.Modified} modificadas · {s.Total} coincidencias." : "Sin filtro evaluado.";
    public string FilterDescription=>"Aplicado: "+Categories.Single(c=>c.Kind==appliedFilter.Kind).Label+
        (appliedFilter.ChangedColumn is {} c ? " · cambio en "+DifferenceRow.Format(c) : "")+
        (appliedFilter.Text.Length>0 ? " · contiene "+DifferenceRow.Format(appliedFilter.Text)+" en "+DifferenceRow.Format(appliedFilter.TextColumn) : "")+
        (DraftFilter()!=appliedFilter ? " · Hay filtros pendientes: pulsa Aplicar." : "");
    private void FilterChanged()=>Refresh(nameof(Category),nameof(ChangedColumn),nameof(TextColumn),nameof(SearchText),nameof(FilterDescription));
    public bool IsBusy { get; private set; }
    public bool CanCancel => IsBusy && cancellation is { IsCancellationRequested: false };
    public bool CanNext => !IsBusy && session != null && next != null;
    public bool CanPrevious => !IsBusy && session != null && Rows.Count > 0 && Rows[0].Difference.Position > firstFilteredPosition;
    public IReadOnlyList<DifferenceRow> Rows { get; private set; } = Array.Empty<DifferenceRow>();
    public DifferenceRow? SelectedRow { get => selectedRow; set { selectedRow = value; Refresh(nameof(SelectedRow), nameof(Details)); } }
    public string Details => SelectedRow?.Details ?? "Selecciona una fila para ver sus valores completos. NULL, cadena vacía y fila ausente se distinguen.";
    public string Status { get; private set; } = "Diff inicial: solo tablas DuckDB planas compatibles. Los demás formatos permiten revisar esquema y clave.";
    public string Counts { get; private set; } = "Desconocidas: sin evaluar. No hay conteos fiables todavía.";
    public string PageLabel { get; private set; } = "Sin página";
    public DiffSummary? Summary => session?.Summary;
    public string ExecutionContext { get; private set; } = "";
    public string ExportPath { get => exportPath; set { exportPath = value ?? ""; Refresh(nameof(ExportPath), nameof(CanExport)); } }
    public bool CanExport => !closed && !IsBusy && session != null && !string.IsNullOrWhiteSpace(ExportPath);
    public Task ExportAsync()
    {
        if (!CanExport) return Task.CompletedTask;
        IsBusy = true; cancellation = new(); RefreshAll();
        return active = WriteReportAsync(session!, ExportPath, revision, cancellation.Token);
    }
    private async Task WriteReportAsync(RowDiffSession result, string path, long version, CancellationToken token)
    {
        var reporting = 1;
        try
        {
            Status = $"Exportando JSON local completo (máximo {LocalReportExporter.MaxRows} diferencias y 256 MiB)…"; Notify(nameof(Status));
            var progress = new Progress<long>(rows =>
            {
                if (Volatile.Read(ref reporting) != 0 && version == revision && !token.IsCancellationRequested)
                { Status = $"Exportando: {rows} de {result.Summary.Total} diferencias…"; Notify(nameof(Status)); }
            });
            await LocalReportExporter.ExportAsync(result, path, token, progress);
            Interlocked.Exchange(ref reporting, 0);
            if (version == revision) Status = "Informe JSON guardado completo. Incluye los valores del diff; compártelo solo cuando tú lo decidas.";
        }
        catch (OperationCanceledException) { if (version == revision) Status = "Exportación cancelada; no se publica un informe parcial."; }
        catch (Exception ex) when (InputError.IsExpected(ex))
        {
            if (version == revision) Status = "No se pudo exportar. " + (ex is IOException
                ? "El destino ya existe, está bloqueado, no es escribible o supera el límite de tamaño. Elige un archivo nuevo local; no se sobrescribe."
                : InputError.Message(ex));
        }
        finally { Interlocked.Exchange(ref reporting, 0); IsBusy = false; cancellation?.Dispose(); cancellation = null; RefreshAll(); }
    }

    public Task StartAsync(DatasetSchema left, DatasetSchema right, KeyMapping keys, string executionContext="")
    {
        if (closed || IsBusy) return Task.CompletedTask;
        Invalidate(); IsBusy = true; cancellation = new(); RefreshAll();
        return active = CreateAsync(left, right, keys, revision, cancellation.Token, executionContext);
    }
    private async Task CreateAsync(DatasetSchema left, DatasetSchema right, KeyMapping keys, long version, CancellationToken token, string executionContext)
    {
        RowDiffSession? candidate = null;
        var reportStages = 1;
        try
        {
            await cleanup;
            Status = "Revalidando fuentes y claves…"; RefreshAll();
            var progress = new Progress<DiffStage>(stage =>
            {
                if (Volatile.Read(ref reportStages) == 0 || version != revision || !IsBusy || token.IsCancellationRequested) return;
                Status = stage switch { DiffStage.Validating => "Revalidando fuentes y claves…", DiffStage.Materializing => "Calculando y guardando diferencias locales…", _ => "Leyendo primera página…" };
                Notify(nameof(Status));
            });
            candidate = await RowDiffSession.CreateAsync(left, right, keys, token, progress);
            var page = await candidate.ReadPageAsync(size: PageSize, token: token);
            token.ThrowIfCancellationRequested();
            if (version != revision) return;
            Interlocked.Exchange(ref reportStages, 0);
            session = candidate; candidate = null; ExecutionContext=executionContext;
            ChangedColumns=[new(null),..session.LeftEvidence.Columns.Where(c=>c.Name!=session.LeftEvidence.Key).Select(c=>new ColumnFilterOption(c.Name))];
            TextColumns=[new(null),..session.LeftEvidence.Columns.Where(c=>c.Type=="VARCHAR").Select(c=>new ColumnFilterOption(c.Name))];
            FilteredSummary=session.Summary; firstFilteredPosition=page.Rows.FirstOrDefault()?.Position ?? 0;
            Counts = $"Añadidas: {session.Summary.Added} · Eliminadas: {session.Summary.Removed} · Modificadas: {session.Summary.Modified} · Desconocidas: 0 (contrato admitido)";
            ApplyPage(page);
            Status = "Resultado local estable. Texto/BLOB binarios; NaN=NaN; ±0 equivalentes; timestamps con zona por instante UTC. Sin conversiones ni tolerancias.";
        }
        catch (OperationCanceledException) { if (version == revision) Status = "Comparación cancelada. No se entrega un resultado parcial."; }
        catch (AmbiguousKeyException) { if (version == revision) Status = "Desconocido: las claves han cambiado o son ambiguas. Recarga y valida; comparación bloqueada."; }
        catch (Exception ex) when (InputError.IsExpected(ex)) { if (version == revision) Status = "Desconocido: " + InputError.Message(ex); }
        finally
        {
            Interlocked.Exchange(ref reportStages, 0);
            try { if (candidate != null) await Task.Run(async () => await candidate.DisposeAsync()); }
            finally { IsBusy = false; cancellation?.Dispose(); cancellation = null; RefreshAll(); }
        }
    }
    public Task NextAsync() => ReadAsync(next);
    public Task PreviousAsync() => CanPrevious ? ReadAsync(new(session!.Id,Rows[0].Difference.Position,appliedFilter),true) : Task.CompletedTask;
    private Task ReadAsync(DiffCursor? cursor,bool previous=false)
    {
        if (closed || IsBusy || session == null || cursor == null) return Task.CompletedTask;
        IsBusy = true; cancellation = new(); RefreshAll();
        return active = ReadPageAsync(session, cursor, revision, previous, cancellation.Token);
    }
    private async Task ReadPageAsync(RowDiffSession result, DiffCursor cursor, long version, bool previous, CancellationToken token)
    {
        try
        {
            Status = "Leyendo página…"; Notify(nameof(Status));
            var page = previous ? await result.ReadPreviousFilteredPageAsync(appliedFilter,cursor,PageSize,token) : await result.ReadFilteredPageAsync(appliedFilter,cursor,PageSize,token);
            token.ThrowIfCancellationRequested();
            if (version == revision) { ApplyPage(page); Status = "Página cargada desde el resultado local estable."; }
        }
        catch (OperationCanceledException) { if (version == revision) Status = "Página cancelada; se conserva la página anterior. Puedes reintentar."; }
        catch (Exception ex) when (InputError.IsExpected(ex)) { if (version == revision) Status = InputError.Message(ex); }
        finally { IsBusy = false; cancellation?.Dispose(); cancellation = null; RefreshAll(); }
    }
    public Task ApplyFilterAsync()
    {
        if(!CanFilter)return Task.CompletedTask;
        IsBusy=true; cancellation=new(); RefreshAll();
        return active=FilterAsync(session!,DraftFilter(),revision,cancellation.Token);
    }
    public Task ResetFilterAsync()
    {
        if(!CanFilter)return Task.CompletedTask;
        category=Categories[0]; changedColumn=new(null); textColumn=new(null); searchText=""; FilterChanged();
        return ApplyFilterAsync();
    }
    private async Task FilterAsync(RowDiffSession result,DiffFilter filter,long version,CancellationToken token)
    {
        try
        {
            Status="Aplicando filtros al snapshot completo…"; Notify(nameof(Status));
            var summary=await result.SummarizeAsync(filter,token);
            var page=await result.ReadFilteredPageAsync(filter,size:PageSize,token:token);
            token.ThrowIfCancellationRequested();
            if(version!=revision)return;
            appliedFilter=filter; FilteredSummary=summary; firstFilteredPosition=page.Rows.FirstOrDefault()?.Position ?? 0;
            ApplyPage(page); Status="Filtro aplicado al snapshot. Exportar JSON conserva el resultado completo, sin filtros.";
        }
        catch(OperationCanceledException) { if(version==revision)Status="Filtro cancelado; se conserva el filtro y la página anteriores."; }
        catch(Exception ex) when(InputError.IsExpected(ex)) { if(version==revision)Status="Filtro rechazado; se conserva el resultado anterior. "+InputError.Message(ex); }
        finally { IsBusy=false; cancellation?.Dispose(); cancellation=null; RefreshAll(); }
    }
    private void ApplyPage(DiffPage page)
    {
        Rows = page.Rows.Select(row => new DifferenceRow(row)).ToArray(); next = page.Next; SelectedRow = null;
        PageLabel = Rows.Count == 0 ? (session!.Summary.Total==0 ? "Sin diferencias" : "Sin coincidencias del filtro") : $"Posiciones {Rows[0].Difference.Position}–{Rows[^1].Difference.Position} del snapshot (máximo {PageSize} en pantalla)";
    }
    public void Cancel() { cancellation?.Cancel(); Notify(nameof(CanCancel)); }
    public void Invalidate()
    {
        revision++; Cancel(); ExecutionContext=""; Rows = Array.Empty<DifferenceRow>(); SelectedRow = null; next = null;
        appliedFilter=new(); FilteredSummary=null; firstFilteredPosition=0; category=Categories[0]; changedColumn=new(null); textColumn=new(null); searchText="";
        ChangedColumns=[new(null)]; TextColumns=[new(null)];
        Counts = "Desconocidas: sin evaluar. La selección cambió; vuelve a comparar."; PageLabel = "Sin página";
        Status = "Diff inicial: solo tablas DuckDB planas compatibles. Se revalidan entradas al comparar.";
        if (session is { } old)
        {
            session = null; var prior = cleanup;
            cleanup = Task.Run(async () => { await prior; await old.DisposeAsync(); });
        }
        RefreshAll();
    }
    public async ValueTask DisposeAsync()
    {
        closed = true; Invalidate(); await active; await cleanup;
    }
    private void RefreshAll() { Refresh(nameof(IsBusy), nameof(CanCancel), nameof(CanNext), nameof(CanPrevious), nameof(Rows), nameof(Status), nameof(Counts), nameof(PageLabel), nameof(Summary), nameof(CanExport), nameof(ExecutionContext),nameof(CanFilter),nameof(ChangedColumns),nameof(TextColumns),nameof(FilteredCounts),nameof(FilteredSummary)); FilterChanged(); }
}
