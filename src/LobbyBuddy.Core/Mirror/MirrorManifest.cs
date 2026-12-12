using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace LobbyBuddy.Core.Mirror;

public sealed record MirrorAsset(string Asset, long Size, string Sha256);

/// <param name="FirstSeenAt">The first mirror run that found this version at resg; absent in manifests written before 2026-12-12.</param>
public sealed record MirrorVersion(string Version, DateTimeOffset CollectedAt, string Asset, long Size, string Sha256, IReadOnlyList<int> Missing,
    DateTimeOffset? FirstSeenAt = null);

/// <summary>The mirror's <c>manifest.json</c>, as written by the data repository's daily job.</summary>
public sealed partial record MirrorManifest(int Schema, DateTimeOffset? CheckedAt, MirrorAsset? VersionsFile, IReadOnlyList<MirrorVersion> Versions)
{
    public static MirrorManifest Parse(string json)
    {
        try
        {
            if (JsonNode.Parse(json) is not JsonObject root) throw new FormatException("manifest is not an object");
            var schema = root["schema"]?.GetValue<int>() ?? throw new FormatException("manifest has no schema");
            if (schema != 1) throw new FormatException($"unsupported manifest schema {schema}");
            var checkedAt = root["checkedAt"] is { } c ? ParseTime(c.GetValue<string>()) : (DateTimeOffset?)null;
            var versionsFile = root["versionsFile"] is JsonObject vf ? ParseAsset(vf) : null;
            var versions = new List<MirrorVersion>();
            foreach (var node in root["versions"]?.AsArray() ?? [])
            {
                var o = node!.AsObject();
                var version = o["version"]!.GetValue<string>();
                if (!SafeName().IsMatch(version) || version.Contains("..")) throw new FormatException($"unsafe version name '{version}'");
                var asset = ParseAsset(o);
                var missing = (o["missing"]?.AsArray() ?? []).Select(m => m!.GetValue<int>()).ToList();
                var firstSeen = o["firstSeenAt"] is { } seen ? ParseTime(seen.GetValue<string>()) : (DateTimeOffset?)null;
                versions.Add(new MirrorVersion(version, ParseTime(o["collectedAt"]!.GetValue<string>()), asset.Asset, asset.Size, asset.Sha256, missing, firstSeen));
            }
            return new MirrorManifest(schema, checkedAt, versionsFile, versions);
        }
        catch (FormatException) { throw; }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or NullReferenceException or ArgumentException)
        {
            throw new FormatException("manifest is malformed: " + ex.Message, ex);
        }
    }

    public string ToJson()
    {
        var root = new JsonObject
        {
            ["schema"] = Schema,
            ["checkedAt"] = CheckedAt is { } c ? Format(c) : null,
            ["versionsFile"] = VersionsFile is { } vf ? AssetNode(vf.Asset, vf.Size, vf.Sha256) : null,
            ["versions"] = new JsonArray(Versions.Select(v =>
            {
                var o = AssetNode(v.Asset, v.Size, v.Sha256);
                o["version"] = v.Version;
                o["collectedAt"] = Format(v.CollectedAt);
                o["missing"] = new JsonArray(v.Missing.Select(m => (JsonNode)m).ToArray());
                if (v.FirstSeenAt is { } seen) o["firstSeenAt"] = Format(seen);
                return (JsonNode)o;
            }).ToArray()),
        };
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    private static JsonObject AssetNode(string asset, long size, string sha) => new() { ["asset"] = asset, ["size"] = size, ["sha256"] = sha };

    private static string Format(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    private static DateTimeOffset ParseTime(string text)
        => DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);

    private static MirrorAsset ParseAsset(JsonObject o)
    {
        var asset = o["asset"]!.GetValue<string>();
        var size = o["size"]!.GetValue<long>();
        var sha = o["sha256"]!.GetValue<string>();
        // The asset becomes a file name next to the manifest: only plain names are accepted.
        if (!SafeName().IsMatch(asset) || asset.Contains("..")) throw new FormatException($"unsafe asset name '{asset}'");
        if (size < 0) throw new FormatException("negative asset size");
        if (!Sha256Hex().IsMatch(sha)) throw new FormatException("asset sha256 is not 64 hex digits");
        return new MirrorAsset(asset, size, sha.ToLowerInvariant());
    }

    [GeneratedRegex("^[0-9A-Za-z._-]+$")]
    private static partial Regex SafeName();

    [GeneratedRegex("^[0-9A-Fa-f]{64}$")]
    private static partial Regex Sha256Hex();
}
