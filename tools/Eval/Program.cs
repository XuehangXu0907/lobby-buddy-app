using System.Text.Json;
using System.Text.Json.Nodes;
using LobbyBuddy.Core.Catalog;
using LobbyBuddy.Eval;
using LobbyBuddy.Windows.League;
using LobbyBuddy.Windows.Ocr;

if (args.Length == 1 && args[0] == "client")
{
    using var lcu = LcuClient.Connect();
    var info = await new ClientInfoCache(Path.Combine(Path.GetTempPath(), "aa-eval-client.json"))
        .RefreshAsync(lcu, LeagueInstall.Find(), CancellationToken.None);
    Console.WriteLine(lcu is null ? "League client not running" : "League client connected");
    Console.WriteLine(info is null ? "no client info" : $"locale {info.Locale}, augments {info.AugmentTable.AsArray().Count}, saved {info.SavedAt:u}");
    return 0;
}

if (args.Length == 3 && args[0] == "preview") return LobbyBuddy.Eval.Preview.Run(args[1], args[2]);

if (args.Length >= 4 && args[0] == "trace")
{
    // trace <recording> <start s> <duration s> [catalog.json]: one line per 10 fps step, for finding label flicker.
    var traceCatalog = AugmentCatalog.FromLcu(JsonNode.Parse(File.ReadAllText(args.Length > 4 ? args[4] : Path.Combine("tests", "fixtures", "catalog", "en_US.json")))!);
    var traceOcr = WindowsTextReader.TryCreate("en-US") ?? throw new InvalidOperationException("en-US OCR language is not installed");
    var inv = System.Globalization.CultureInfo.InvariantCulture;
    return Trace.Run(traceCatalog, traceOcr, args[1], double.Parse(args[2], inv), double.Parse(args[3], inv));
}

var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
if (args.Length < 2) { Console.Error.WriteLine("usage: Eval screens|fullgame <manifest.json> [catalog.json]"); return 2; }
var catalogPath = args.Length > 2 ? args[2] : Path.Combine("tests", "fixtures", "catalog", "en_US.json");
var catalog = AugmentCatalog.FromLcu(JsonNode.Parse(File.ReadAllText(catalogPath))!);
var ocr = WindowsTextReader.TryCreate("en-US") ?? throw new InvalidOperationException("en-US OCR language is not installed");
var manifest = File.ReadAllText(args[1]);

return args[0] switch
{
    "screens" => Screens(JsonSerializer.Deserialize<ScreenCase[]>(manifest, opts)!),
    "fullgame" => FullGames(JsonSerializer.Deserialize<GameCase[]>(manifest, opts)!),
    _ => 2,
};

int Screens(ScreenCase[] screens)
{
    int picked = 0, read = 0, agree = 0, disagree = 0, slots = 0;
    var ms = new List<double>();
    foreach (var s in screens)
    {
        var start = s.Pick_source_time - 3;
        var picks = new List<PickEventRow>();
        var visibleAt = new List<(double T, LobbyBuddy.Core.Screen.VisibleCards? V)>();
        Pipeline.Run(catalog, ocr, s.Recording, start, 4.5, r =>
        {
            ms.Add(r.Ms);
            visibleAt.Add((r.Time.TotalSeconds, r.Visible));
            foreach (var p in r.Picks) picks.Add(new PickEventRow(p.Time.TotalSeconds, p.Layout, p.Slot, p.AugmentId));
        });
        var expected = catalog.Match(s.Pick)?.Augment.Id;
        var ev = picks.OrderBy(p => Math.Abs(p.T - s.Pick_source_time)).FirstOrDefault();
        var ok = ev is not null && Math.Abs(ev.T - s.Pick_source_time) <= 1 && ev.Id == expected;
        if (ok) picked++;
        else Console.WriteLine($"  PICK MISS {s.Key}: want {s.Pick} ({expected}) at {s.Pick_source_time:F2}; got " +
            (picks.Count == 0 ? "no event" : string.Join(", ", picks.Select(p => $"{catalog.Get(p.Id)?.Name} L{p.Layout}s{p.Slot} @{p.T:F2}"))));

        var target = s.Pick_source_time - 1.2;
        var vis = visibleAt.OrderBy(v => Math.Abs(v.T - target)).First().V;
        for (var i = 0; i < s.Layout; i++)
        {
            slots++;
            var spikeName = s.Ocr_names_spike1[i];
            var spikeId = spikeName is null ? (int?)null : catalog.Match(spikeName)?.Augment.Id;
            var ours = vis is not null && vis.Layout == s.Layout && i < vis.AugmentIds.Count ? vis.AugmentIds[i] : null;
            if (ours is not null) read++;
            if (ours is not null && spikeId is not null)
            {
                if (ours == spikeId) agree++;
                else
                {
                    disagree++;
                    Console.WriteLine($"  DISAGREE {s.Key} slot {i}: ours {catalog.Get(ours.Value)?.Name} vs spike1 '{spikeName}' -> {catalog.Get(spikeId.Value)?.Name}");
                }
            }
            else if (ours is null)
                Console.WriteLine($"  UNREAD {s.Key} slot {i}: visible={(vis is null ? "none" : "L" + vis.Layout)} spike1='{spikeName}'");
        }
    }
    Console.WriteLine($"picked augment identified {picked}/{screens.Length}");
    Console.WriteLine($"card names: read {read}/{slots}, agreeing with spike reads {agree}/{slots}, disagreeing {disagree}");
    Console.WriteLine($"ms per frame: mean {ms.Average():F1}, p95 {ms.OrderBy(x => x).ElementAt((int)(ms.Count * 0.95)):F1}");
    return 0;
}

int FullGames(GameCase[] games)
{
    int found = 0, right = 0, logged = 0, falseEvents = 0, frames = 0;
    var ms = new List<double>();
    foreach (var g in games)
    {
        var duration = Duration(g.Recording);
        var events = new List<PickEventRow>();
        var count = 0;
        Console.WriteLine($"{g.Game}: {duration:F0} s");
        Pipeline.Run(catalog, ocr, g.Recording, 0, duration, r =>
        {
            ms.Add(r.Ms);
            foreach (var p in r.Picks) events.Add(new PickEventRow(p.Time.TotalSeconds, p.Layout, p.Slot, p.AugmentId));
            if (++count % 1000 == 0) Console.WriteLine($"  frame {count}, {r.Time.TotalSeconds:F0} s, ms mean {ms.Average():F1}");
        });
        frames += count;
        foreach (var p in g.Picks)
        {
            logged++;
            var expected = catalog.Match(p.Name)?.Augment.Id;
            var ev = events.Where(e => Math.Abs(e.T - p.Source_t) <= 1).OrderBy(e => Math.Abs(e.T - p.Source_t)).FirstOrDefault();
            if (ev is null) { Console.WriteLine($"  MISSED {p.Name} at {p.Source_t:F2}"); continue; }
            found++;
            if (ev.Id == expected) right++;
            else Console.WriteLine($"  WRONG NAME {p.Name} at {p.Source_t:F2}: got {catalog.Get(ev.Id)?.Name}");
        }
        foreach (var e in events)
            if (!g.Picks.Any(p => Math.Abs(e.T - p.Source_t) <= 1))
            {
                falseEvents++;
                Console.WriteLine($"  FALSE EVENT at {e.T:F2}: {catalog.Get(e.Id)?.Name} L{e.Layout}s{e.Slot}");
            }
    }
    Console.WriteLine($"picks found {found}/{logged}, names right {right}/{logged}, false events {falseEvents}");
    Console.WriteLine($"ms per frame: mean {ms.Average():F1}, p95 {ms.OrderBy(x => x).ElementAt((int)(ms.Count * 0.95)):F1} over {frames} frames");
    return 0;
}

static double Duration(string recording)
{
    var psi = new System.Diagnostics.ProcessStartInfo("ffprobe", $"-v error -show_entries format=duration -of csv=p=0 \"{recording}\"")
    { RedirectStandardOutput = true, UseShellExecute = false };
    using var p = System.Diagnostics.Process.Start(psi)!;
    var text = p.StandardOutput.ReadToEnd();
    p.WaitForExit();
    return double.Parse(text.Trim(), System.Globalization.CultureInfo.InvariantCulture);
}

internal sealed record PickEventRow(double T, int Layout, int Slot, int Id);
internal sealed record ScreenCase(string Key, string Recording, string Pick, int Layout, double Pick_source_time, string?[] Ocr_names_spike1);
internal sealed record GamePick(string Name, double Source_t);
internal sealed record GameCase(string Game, string Recording, GamePick[] Picks);
