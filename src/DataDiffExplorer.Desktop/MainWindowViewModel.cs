using DataDiffExplorer.Core;

namespace DataDiffExplorer.Desktop;

public sealed class MainWindowViewModel : ObservableModel
{
    private readonly LocalSourceReader reader;
    public SourceSelectionViewModel Left { get; }
    public SourceSelectionViewModel Right { get; }
    public bool IsBusy { get; private set; }
    public bool CanOpen => !IsBusy && !Left.IsBusy && !Right.IsBusy;
    public bool CanValidate => CanOpen && Left.IdentityReady && Right.IdentityReady;
    public bool IdentityValidated { get; private set; }
    public string Status { get; private set; } = "Carga dos fuentes y elige sus claves. Texto comparado en binario, sin normalización.";
    public IReadOnlyList<string> Changes { get; private set; } = Array.Empty<string>();

    public MainWindowViewModel(LocalSourceReader reader)
    {
        this.reader = reader;
        Left = new(reader, "Fuente izquierda"); Right = new(reader, "Fuente derecha");
        Left.PropertyChanged += SideChanged; Right.PropertyChanged += SideChanged;
    }
    private void SideChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SourceSelectionViewModel.Revision))
        {
            IdentityValidated = false; Changes = Array.Empty<string>();
            Status = "Selección modificada. Valida de nuevo antes de comparar filas.";
            Refresh(nameof(IdentityValidated), nameof(Changes), nameof(Status));
        }
        Refresh(nameof(CanOpen), nameof(CanValidate));
    }
    public async Task ValidateAsync()
    {
        if (!CanValidate) return;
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
                ? (report.Changes.Count == 0 ? "Claves únicas y completas. Esquemas compatibles. La revisión de filas todavía no está conectada."
                    : $"Claves únicas y completas; {report.Changes.Count} diferencias de esquema requieren revisión.")
                : $"ADVERTENCIA: identidad ambigua. Izquierda: {quality.Left.MissingRows} ausentes y {quality.Left.DuplicateGroups} grupos duplicados; derecha: {quality.Right.MissingRows} ausentes y {quality.Right.DuplicateGroups} grupos duplicados. Comparación bloqueada.";
        }
        catch (Exception ex) when (InputError.IsExpected(ex)) { Status = InputError.Message(ex); }
        finally { IsBusy = false; RefreshAll(); }
    }
    private void RefreshAll() => Refresh(nameof(IsBusy), nameof(CanOpen), nameof(CanValidate), nameof(IdentityValidated), nameof(Status), nameof(Changes));
    private static string Label(SchemaChangeKind kind) => kind switch
    {
        SchemaChangeKind.Added => "Añadida", SchemaChangeKind.Removed => "Eliminada",
        SchemaChangeKind.TypeChanged => "Tipo distinto", SchemaChangeKind.NullabilityChanged => "Nulabilidad distinta",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}
