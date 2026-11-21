namespace Restopdv.PrintAgent.App;

/// <summary>Entrega trabalho à UI sem depender de SynchronizationContext.Current em background.</summary>
internal sealed class TrayUiCoordinator : IDisposable
{
    private readonly Control _dispatcher = new();
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private volatile bool _disposed;
    private bool _applying;
    internal TrayUiCoordinator() { _dispatcher.CreateControl(); }
    internal void Post(Action action)
    {
        if (_disposed || _dispatcher.IsDisposed || !_dispatcher.IsHandleCreated) return;
        try { _dispatcher.BeginInvoke(new Action(() => { if (!_disposed) action(); })); }
        catch (InvalidOperationException) when (_disposed || _dispatcher.IsDisposed) { }
    }
    internal void BindAutoStart(ToolStripMenuItem item, Action<bool> userChange)
    {
        EnsureUi(); item.CheckStateChanged += (_, _) => { if (!_applying && !_disposed) userChange(item.Checked); };
    }
    internal void SetAutoStart(ToolStripMenuItem item, bool enabled)
    {
        EnsureUi(); _applying = true;
        try { item.Checked = enabled; }
        finally { _applying = false; }
    }
    private void EnsureUi() { if (Environment.CurrentManagedThreadId != _thread) throw new InvalidOperationException("Atualização da bandeja fora da UI Thread."); }
    public void Dispose() { _disposed = true; _dispatcher.Dispose(); }
}
