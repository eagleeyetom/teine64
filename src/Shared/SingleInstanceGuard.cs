using System;
using System.Threading;

internal sealed class SingleInstanceGuard : IDisposable
{
    private readonly Mutex? _mutex;

    internal bool IsFirstInstance { get; }

    internal SingleInstanceGuard(string name)
    {
        _mutex = new Mutex(initiallyOwned: true, name, out bool createdNew);
        IsFirstInstance = createdNew;
        if (!createdNew)
        {
            _mutex.Dispose();
            _mutex = null;
        }
    }

    public void Dispose() => _mutex?.Dispose();
}
