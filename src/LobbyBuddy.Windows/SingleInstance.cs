namespace LobbyBuddy.Windows;

/// <summary>Named-mutex guard so only one copy of the app runs per Windows session.</summary>
public static class SingleInstance
{
    /// <summary>Owns the mutex <paramref name="name"/>, or returns null when another holder exists. Dispose on the same thread.</summary>
    public static IDisposable? TryAcquire(string name)
    {
        var mutex = new Mutex(initiallyOwned: true, name, out var createdNew);
        if (createdNew) return new Holder(mutex);
        mutex.Dispose();
        return null;
    }

    private sealed class Holder(Mutex mutex) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            mutex.ReleaseMutex();
            mutex.Dispose();
        }
    }
}
