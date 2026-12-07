using DataDiffExplorer.Core;

namespace DataDiffExplorer.Desktop;

public sealed class MainWindowViewModel : ObservableModel
{
    private readonly LocalSourceReader reader;
    public SourceSelectionViewModel Left { get; }
    public SourceSelectionViewModel Right { get; }
    public DiffReviewViewModel Review { get; } = new();
    public ComparisonProfilesViewModel Profiles { get; }
    public bool IsBusy { get; private set; }
    public bool CanOpen => Profiles is not { IsBusy: true } && !IsBusy && !Left.IsBusy && !Right.IsBusy && !Review.IsBusy;
    public bool CanValidate => CanOpen && Left.IdentityReady && Right.IdentityReady;
    public bool CanCompare => CanOpen && IdentityValidated && Left.CurrentSchema?.Schema.Source.Format == DatasetFormat.DuckDb && Right.CurrentSchema?.Schema.Source.Format == DatasetFormat.DuckDb;
    public bool IdentityValidated { get; private set; }
    public string Status { get; private set; } = "Carga dos fuentes y elige sus claves. Texto comparado en binario, sin normalización.";
    public IReadOnlyList<string> Changes { get; private set; } = Array.Empty<string>();

    public MainWindowViewModel(LocalSourceReader reader)
    {
        this.reader = reader;
        Left = new(reader, "Fuente izquierda"); Right = new(reader, "Fuente derecha");
        Profiles=new(Review,()=>CanCompare ? new(Left.CurrentSchema!.Schema,Right.CurrentSchema!.Schema,new(Left.SelectedKey!.Name,Right.SelectedKey!.Name)) : null,
            ()=>CanOpen,prepared=>
            {
                Left.RestoreProfile(prepared.Left,prepared.Keys.LeftColumn); Right.RestoreProfile(prepared.Right,prepared.Keys.RightColumn);
                IdentityValidated=true; Changes=Array.Empty<string>(); Status="Perfil revalidado: las fuentes actuales figuran en la selección. Se calcula un resultado nuevo."; RefreshAll();
            });
        Profiles.PropertyChanged+=(_,e)=> { if(e.PropertyName==nameof(Profiles.IsBusy))Refresh(nameof(CanOpen),nameof(CanValidate),nameof(CanCompare)); };
        Left.PropertyChanged += SideChanged; Right.PropertyChanged += SideChanged;
        Review.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Review.IsBusy)) { Refresh(nameof(CanOpen), nameof(CanValidate), nameof(CanCompare)); Profiles.RefreshAvailability(); } };
    }
    private void SideChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SourceSelectionViewModel.Revision))
        {
            IdentityValidated = false; Changes = Array.Empty<string>();
            Review.Invalidate();
            Status = "Selección modificada. Valida de nuevo antes de comparar filas.";
            Refresh(nameof(IdentityValidated), nameof(Changes), nameof(Status));
        }
        Refresh(nameof(CanOpen), nameof(CanValidate), nameof(CanCompare)); Profiles.RefreshAvailability();
    }
    public async Task ValidateAsync()
    {
        if (!CanValidate) return;
        Review.Invalidate();
        var a = Left.CurrentSchema!; var b = Right.CurrentSchema!;
        var aKey = Left.SelectedKey!; var bKey = Right.SelectedKey!;
        var aRevision = Left.Revision; var bRevision = Right.Revision;
        IsBusy = true; IdentityValidated = false; Changes = Array.Empty<string>();
        Status = "Comprobando identidad de filas…"; RefreshAll();
        try
        {
            if (aKey.Type != bKey.Type) throw new ArgumentException("Las claves deben tener el mismo tipo exacto; no se convierten automáticamente.");
            var quality = new KeyValidation(await reader.CheckKeyAsync(a, aKey.Name), await reader.CheckKeyAsync(b, bKey.Name));
            if (Left.Revision != aRevision || Right.Revision != bRevision) throw new ArgumentException("La selección cambió durante la validación. Vuelve a validar.");
            var report = SchemaComparisonService.Compare(a.Schema, b.Schema);
            Changes = report.Changes.Select(c => $"{Label(c.Kind)}: {c.Column} · {c.Before ?? "—"} → {c.After ?? "—"}")
                .Concat(report.OrderChanged ? ["Orden distinto: columnas emparejadas por nombre."] : Array.Empty<string>()).ToArray();
            IdentityValidated = quality.IsValid;
            Status = quality.IsValid
                ? (report.Changes.Count == 0 ? "Claves únicas y completas. Esquemas compatibles. El diff inicial admite tablas DuckDB planas."
                    : $"Claves únicas y completas; {report.Changes.Count} diferencias de esquema requieren revisión.")
                : $"ADVERTENCIA: identidad ambigua. Izquierda: {quality.Left.MissingRows} ausentes y {quality.Left.DuplicateGroups} grupos duplicados; derecha: {quality.Right.MissingRows} ausentes y {quality.Right.DuplicateGroups} grupos duplicados. Comparación bloqueada.";
        }
        catch (Exception ex) when (InputError.IsExpected(ex)) { Status = InputError.Message(ex); }
        finally { IsBusy = false; RefreshAll(); }
    }
    public Task CompareAsync() => CanCompare ? Review.StartAsync(Left.CurrentSchema!.Schema, Right.CurrentSchema!.Schema,
        new(Left.SelectedKey!.Name, Right.SelectedKey!.Name)) : Task.CompletedTask;
    public async Task<bool> TryCloseAsync()
    {
        try { await Profiles.DisposeAsync(); await Review.DisposeAsync(); return true; }
        catch (Exception ex) when (InputError.IsExpected(ex))
        { Status = "No se pudo limpiar el resultado temporal. Cierra de nuevo para reintentar: " + InputError.Message(ex); Notify(nameof(Status)); return false; }
    }
    private void RefreshAll() { Refresh(nameof(IsBusy), nameof(CanOpen), nameof(CanValidate), nameof(CanCompare), nameof(IdentityValidated), nameof(Status), nameof(Changes)); Profiles.RefreshAvailability(); }
    private static string Label(SchemaChangeKind kind) => kind switch
    {
        SchemaChangeKind.Added => "Añadida", SchemaChangeKind.Removed => "Eliminada",
        SchemaChangeKind.TypeChanged => "Tipo distinto", SchemaChangeKind.NullabilityChanged => "Nulabilidad distinta",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}
