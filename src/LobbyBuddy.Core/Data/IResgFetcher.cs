namespace LobbyBuddy.Core.Data;

public interface IResgFetcher
{
    /// <summary>Returns the text of <c>path</c> (like <c>api/v1/versions.js</c>) under the resg CDN.</summary>
    /// <exception cref="ResgNotFoundException">The server answered 404.</exception>
    /// <exception cref="ResgUnavailableException">The file could not be fetched, also after retries.</exception>
    Task<string> GetAsync(string path, CancellationToken ct);

    /// <summary>When the source first listed <paramref name="version"/>, if it records that (the mirror does).</summary>
    DateTimeOffset? FirstSeen(string version) => null;
}

public class ResgNotFoundException(string path) : Exception($"resg has no file {path}");

public class ResgUnavailableException(string message, Exception? inner = null) : Exception(message, inner);
