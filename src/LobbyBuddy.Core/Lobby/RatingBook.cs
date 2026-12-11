namespace LobbyBuddy.Core.Lobby;

public enum RatingState { Loading, Ready, Failed }

/// <summary>A player's rating as the book holds it; Rating and Source ("sgp" or "client") only when Ready.</summary>
public sealed record RatingEntry(RatingState State, double? Rating, string? Source);

/// <summary>
/// The lobby members' Mayhem ratings (history.js createRatings), loaded from their match history at most four
/// players at once. A ready rating is kept for <see cref="Ttl"/>; a failed one is loaded again by the next load.
/// Ratings feed the balance only; they are never shown.
/// </summary>
public sealed class RatingBook(MatchHistory history, TimeProvider time, Action<string>? log = null)
{
    public static readonly TimeSpan Ttl = TimeSpan.FromMinutes(30);
    public const int Concurrency = 4;

    private static readonly RatingEntry LoadingEntry = new(RatingState.Loading, null, null);
    private static readonly RatingEntry FailedEntry = new(RatingState.Failed, null, null);

    // A load running for a player: the token it runs under, and the slot it puts back if that token is cancelled
    // (null: the player had no entry).
    private sealed class Pending(CancellationToken token, Slot? before)
    {
        public CancellationToken Token { get; } = token;
        public Slot? Before { get; } = before;
    }

    // Load: the load running for the player, if any; a ready entry being refreshed keeps its rating meanwhile.
    private sealed record Slot(RatingEntry Entry, DateTimeOffset At, Pending? Load);

    private readonly Lock _gate = new();
    private readonly Dictionary<string, Slot> _slots = new(StringComparer.Ordinal);

    /// <summary>
    /// Loads the players that need it: unknown, failed, or ready for <see cref="Ttl"/> or longer; not those a load
    /// with a live token already runs for. A load whose token is cancelled is taken over: only the newer load's
    /// result is kept. <paramref name="onChange"/> runs after each player. A player whose history cannot be read
    /// is logged (without the puuid) and marked failed; a cancelled load puts back what the player had before and
    /// logs nothing. A failing <paramref name="onChange"/> is logged by type. This does not throw.
    /// </summary>
    public async Task LoadAsync(IEnumerable<string> puuids, Action? onChange, CancellationToken ct)
    {
        var queue = new Queue<(string Puuid, Pending Load)>();
        lock (_gate)
        {
            foreach (var puuid in puuids.Distinct(StringComparer.Ordinal))
            {
                var old = _slots.GetValueOrDefault(puuid);
                if (!NeedsLoad(old)) continue;
                // Taking over a cancelled load: what that load would put back is still what the player had.
                var load = new Pending(ct, old?.Load is { } cancelled ? cancelled.Before : old);
                queue.Enqueue((puuid, load));
                // Keep a stale rating visible while it refreshes.
                _slots[puuid] = old is { Entry.State: RatingState.Ready }
                    ? old with { Load = load }
                    : new Slot(LoadingEntry, default, load);
            }
        }

        async Task WorkAsync()
        {
            while (true)
            {
                (string Puuid, Pending Load) next;
                lock (_gate)
                {
                    if (!queue.TryDequeue(out next)) return;
                }
                await LoadOneAsync(next.Puuid, next.Load, ct);
                try
                {
                    onChange?.Invoke();
                }
                catch (Exception e)
                {
                    // The other players still load; a handler's failure must not leave them loading for good.
                    log?.Invoke($"ratings: change handler failed ({e.GetType().Name})");
                }
            }
        }

        var workers = new Task[Math.Min(Concurrency, queue.Count)];
        for (var i = 0; i < workers.Length; i++) workers[i] = WorkAsync();
        await Task.WhenAll(workers);
    }

    /// <summary>The player's entry; null for a player never loaded.</summary>
    public RatingEntry? Get(string puuid)
    {
        lock (_gate) return _slots.TryGetValue(puuid, out var slot) ? slot.Entry : null;
    }

    // Called under the lock.
    private bool NeedsLoad(Slot? slot)
    {
        if (slot is null) return true;
        if (slot.Load is { } load) return load.Token.IsCancellationRequested;
        return slot.Entry.State == RatingState.Failed || time.GetUtcNow() - slot.At >= Ttl;
    }

    private async Task LoadOneAsync(string puuid, Pending load, CancellationToken ct)
    {
        Slot? next;
        try
        {
            var games = await history.FetchMayhemGamesAsync(puuid, ct);
            next = new Slot(new RatingEntry(RatingState.Ready, Rating.PlayerRating(games.Games, puuid).Rating, games.Source), time.GetUtcNow(), null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            next = load.Before;
        }
        catch (Exception e)
        {
            log?.Invoke($"ratings: a player failed ({MatchHistory.ReasonOf(e, null, puuid)})");
            next = new Slot(FailedEntry, time.GetUtcNow(), null);
        }
        lock (_gate)
        {
            // A newer load took the player over after this one was cancelled; its result counts.
            if (!_slots.TryGetValue(puuid, out var current) || current.Load != load) return;
            if (next is null) _slots.Remove(puuid);
            else _slots[puuid] = next;
        }
    }
}
