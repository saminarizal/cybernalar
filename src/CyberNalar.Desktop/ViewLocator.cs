using Avalonia.Controls;
using Avalonia.Controls.Templates;
using CyberNalar.Desktop.ViewModels;

namespace CyberNalar.Desktop;

/// <summary>
/// Memetakan ViewModel ke View berdasarkan nama: CyberNalar.Desktop.ViewModels.X.FooViewModel → CyberNalar.Desktop.Views.X.FooView.
/// Peta dibangun sekali dari tipe di assembly ini (tanpa refleksi per render).
/// </summary>
public sealed class ViewLocator : IDataTemplate
{
    private static readonly Dictionary<Type, Type> Map = typeof(ViewLocator).Assembly.GetTypes()
        .Where(t => typeof(ViewModelBase).IsAssignableFrom(t) && !t.IsAbstract)
        .Select(vm => (vm, view: typeof(ViewLocator).Assembly.GetType(vm.FullName!.Replace(".ViewModels.", ".Views.", StringComparison.Ordinal).Replace("ViewModel", "View", StringComparison.Ordinal))))
        .Where(p => p.view is not null && typeof(Control).IsAssignableFrom(p.view))
        .ToDictionary(p => p.vm, p => p.view!);

    public static bool HasView(Type viewModelType) => Map.ContainsKey(viewModelType);

    public Control? Build(object? param)
    {
        if (param is null)
        {
            return null;
        }
        return Map.TryGetValue(param.GetType(), out var viewType)
            ? (Control)Activator.CreateInstance(viewType)!
            : new TextBlock { Text = $"No view has been created for {param.GetType().Name}." };
    }

    public bool Match(object? data) => data is ViewModelBase && Map.ContainsKey(data.GetType());
}
