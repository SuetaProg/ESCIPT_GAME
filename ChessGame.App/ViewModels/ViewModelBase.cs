using System.Reactive.Disposables;
using ReactiveUI;

namespace ChessGame.App.ViewModels;

public abstract class ViewModelBase : ReactiveObject, IDisposable
{
    private bool _disposed;
    protected CompositeDisposable Disposables { get; } = new();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (disposing) Disposables.Dispose();
    }
}
