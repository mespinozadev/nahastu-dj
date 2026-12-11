using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace DjApp.UI.ViewModels;

/// <summary>Base de los ViewModels: avisa a la pantalla solo cuando un valor cambia de verdad.</summary>
public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }

    protected void Raise([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>Comando de botón que ejecuta una acción.</summary>
public sealed class RelayCommand(Action<object?> run) : ICommand
{
    public RelayCommand(Action run) : this(_ => run()) { }

#pragma warning disable CS0067 // siempre se puede ejecutar
    public event EventHandler? CanExecuteChanged;
#pragma warning restore CS0067

    public bool CanExecute(object? parameter) => true;
    public void Execute(object? parameter) => run(parameter);
}
