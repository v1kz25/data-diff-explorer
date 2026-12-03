using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace DataDiffExplorer.Desktop;

public abstract class ObservableModel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Notify([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
    protected void Refresh(params string[] names) { foreach (var name in names) Notify(name); }
}
