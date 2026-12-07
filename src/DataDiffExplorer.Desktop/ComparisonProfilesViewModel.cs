using DataDiffExplorer.Core;

namespace DataDiffExplorer.Desktop;

public sealed record ProfileSelection(DatasetSchema Left, DatasetSchema Right, KeyMapping Keys);

public sealed class ComparisonProfilesViewModel(DiffReviewViewModel review, Func<ProfileSelection?> selection,
    Func<bool> canOperate, Action<PreparedProfileComparison> apply) : ObservableModel, IAsyncDisposable
{
    private string path="";
    private bool relativePaths=true,acceptChanged,closed;
    private LoadedComparisonProfile? loaded;
    private CancellationTokenSource? cancellation;
    private Task active=Task.CompletedTask;
    private long revision;
    public string PathText
    {
        get=>path;
        set { value??=""; if(path==value)return; path=value; revision++; Cancel(); loaded=null; acceptChanged=false; Status="Ruta de perfil modificada. Carga una configuración o guarda un perfil nuevo."; RefreshAll(); }
    }
    public bool RelativePaths { get=>relativePaths; set {relativePaths=value;Notify();} }
    public bool AcceptChangedFiles { get=>acceptChanged; set {acceptChanged=value;Notify();} }
    public bool IsBusy { get; private set; }
    public bool CanEdit=>!closed && !IsBusy && canOperate();
    public bool CanSave=>CanEdit && !string.IsNullOrWhiteSpace(PathText) && selection()!=null;
    public bool CanLoad=>CanEdit && !string.IsNullOrWhiteSpace(PathText);
    public bool CanRun=>CanEdit && loaded!=null;
    public bool CanCancel=>IsBusy;
    public bool ReviewReady=>review.Summary!=null;
    public string Status { get; private set; }="Perfiles de comparación DuckDB. Cargar muestra configuración; no abre fuentes.";
    public string Preview=>loaded==null ? "Sin perfil cargado." :
        $"Izquierda: {loaded.LeftPath}\nTabla: {DifferenceRow.Format(loaded.Profile.Left.Table.ToString())} · Clave: {DifferenceRow.Format(loaded.Profile.Left.Key)}\nSHA256 esperado: {loaded.Profile.Left.Evidence.Sha256}\n\n"+
        $"Derecha: {loaded.RightPath}\nTabla: {DifferenceRow.Format(loaded.Profile.Right.Table.ToString())} · Clave: {DifferenceRow.Format(loaded.Profile.Right.Key)}\nSHA256 esperado: {loaded.Profile.Right.Evidence.Sha256}\n\nLas fuentes solo se abren al guardar o reejecutar explícitamente; cargar el JSON no las abre.";

    public Task SaveAsync()
    {
        if(!CanSave || selection() is not {} chosen) return Task.CompletedTask;
        var destination=PathText; var relative=RelativePaths;
        return Begin("Revalidando configuración y calculando SHA256 de las fuentes…",async(token,version)=>
        {
            var saved=await ComparisonProfiles.SaveAsync(chosen.Left,chosen.Right,chosen.Keys,destination,relative,token);
            if(version!=revision)return;
            loaded=saved; acceptChanged=false;
            Status="Perfil guardado, sin filas ni sobrescritura. Incluye rutas/esquemas/hashes; mantenlo local o revísalo antes de compartir.";
        });
    }
    public Task LoadAsync()
    {
        if(!CanLoad)return Task.CompletedTask;
        var location=PathText;
        return Begin("Leyendo solo el JSON del perfil…",async(token,version)=>
        {
            loaded=null; acceptChanged=false;
            var candidate=await ComparisonProfiles.LoadAsync(location,token);
            if(version!=revision)return;
            loaded=candidate;
            Status="Configuración cargada sin abrir datasets. Revisa las rutas; reejecutar calculará hashes y validará fuentes/claves.";
        });
    }
    public Task RunAsync()
    {
        if(!CanRun)return Task.CompletedTask;
        var profile=loaded!; var accept=AcceptChangedFiles; acceptChanged=false;
        review.Invalidate();
        return Begin("Comprobando motor, SHA256, esquema y claves. No se reutiliza el resultado anterior…",async(token,version)=>
        {
            await using var prepared=await ComparisonProfiles.PrepareAsync(profile,accept,token);
            token.ThrowIfCancellationRequested(); if(version!=revision)return;
            apply(prepared);
            var context=prepared.LeftChanged || prepared.RightChanged
                ? "Perfil: archivos con SHA256/tamaño distintos aceptados explícitamente; resultado de los archivos actuales."
                : "Perfil: SHA256 y tamaños coinciden; esquema y claves revalidados para esta ejecución.";
            using var cancel=token.Register(review.Cancel);
            var work=review.StartAsync(prepared.Left,prepared.Right,prepared.Keys,context);
            if(token.IsCancellationRequested)review.Cancel();
            await work;
            token.ThrowIfCancellationRequested();
            if(version==revision) Status=review.Summary!=null ? context : review.Status;
        });
    }
    private Task Begin(string message,Func<CancellationToken,long,Task> operation)
    {
        IsBusy=true; cancellation=new(); Status=message;
        active=PerformAsync(operation,revision,cancellation.Token);
        RefreshAll(); return active;
    }
    private async Task PerformAsync(Func<CancellationToken,long,Task> operation,long version,CancellationToken token)
    {
        try { await operation(token,version); }
        catch(OperationCanceledException) { if(version==revision)Status="Operación de perfil cancelada; no se entrega un resultado parcial."; }
        catch(AmbiguousKeyException) { if(version==revision)Status="Claves ausentes o duplicadas: reejecución bloqueada. Revisa los archivos actuales."; }
        catch(Exception ex) when(InputError.IsExpected(ex))
        { if(version==revision)Status=ex is IOException ? "No se pudo leer/guardar el perfil o fuente: archivo ausente, bloqueado, destino existente o WAL/journal activo. No se sobrescribe." : InputError.Message(ex); }
        finally { IsBusy=false; cancellation?.Dispose(); cancellation=null; RefreshAll(); }
    }
    public void Cancel() { cancellation?.Cancel(); if(IsBusy)review.Cancel(); }
    public void RefreshAvailability()=>Refresh(nameof(CanEdit),nameof(CanSave),nameof(CanLoad),nameof(CanRun));
    private void RefreshAll()=>Refresh(nameof(PathText),nameof(RelativePaths),nameof(AcceptChangedFiles),nameof(IsBusy),nameof(CanEdit),nameof(CanSave),nameof(CanLoad),nameof(CanRun),nameof(CanCancel),nameof(Status),nameof(Preview));
    public async ValueTask DisposeAsync() { closed=true; Cancel(); await active; RefreshAll(); }
}
