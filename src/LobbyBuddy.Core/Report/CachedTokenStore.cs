namespace LobbyBuddy.Core.Report;

/// <summary>
/// Reads <paramref name="inner"/> once and keeps the token in memory, so the window can ask on every redraw; a save goes
/// through to <paramref name="inner"/> first and is remembered only when it succeeded.
/// </summary>
public sealed class CachedTokenStore(IBotTokenStore inner) : IBotTokenStore
{
    private string? _token;
    private bool _loaded;

    public string? Load()
    {
        if (!_loaded)
        {
            _token = inner.Load();
            _loaded = true;
        }
        return _token;
    }

    public void Save(string? token)
    {
        inner.Save(token);
        _token = token;
        _loaded = true;
    }
}
