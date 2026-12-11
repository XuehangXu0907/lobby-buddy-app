using LobbyBuddy.Core.Advice;
using LobbyBuddy.Core.Catalog;
using LobbyBuddy.Core.Data;
using LobbyBuddy.Core.Localization;
using LobbyBuddy.Core.Screen;
using LobbyBuddy.Core.Session;

namespace LobbyBuddy.Core.Engine;

/// <summary>
/// What one frame produced: when to capture next, the picks it decided, the card screen on display, and per layout
/// read this frame, which slots read as a catalog name (<see cref="PipelineResult.GoodReads"/>).
/// </summary>
public sealed record EngineTick(
    TimeSpan NextDelay, IReadOnlyList<PickEvent> Picks, VisibleCards? Visible, IReadOnlyDictionary<int, IReadOnlyList<bool>> GoodReads);

/// <summary>
/// Turns captured frames into labels and picks for one game at a time. Frames come from one capture thread;
/// <see cref="StartGame"/>, <see cref="SetData"/> and <see cref="EndGame"/> may come from another.
/// </summary>
public sealed class AdvisorEngine(AugmentCatalog clientCatalog, ITextReader? ocr, ILabelSink sink, Func<Lang> lang, Func<bool> showSynergy)
{
    private static readonly IReadOnlyDictionary<int, IReadOnlyList<bool>> NoReads = new Dictionary<int, IReadOnlyList<bool>>();
    private readonly object _gate = new();
    private readonly FramePipeline _pipeline = new(clientCatalog, ocr);
    private GameSession? _session;
    private ChampionData? _data;
    private TierLines? _lines; // computed once per statistics, beside _data
    private ScreenMap? _map;

    public void StartGame(GameSession session, ChampionData? data)
    {
        lock (_gate)
        {
            _session = session;
            _data = data;
            _lines = data is null ? null : TierLines.From(data.Stats);
            _pipeline.Reset();
        }
    }

    /// <summary>Statistics that arrived after the game started (picks are tracked meanwhile).</summary>
    public void SetData(ChampionData? data)
    {
        lock (_gate)
        {
            _data = data;
            _lines = data is null ? null : TierLines.From(data.Stats);
        }
    }

    /// <summary>Hides the labels and forgets the card history; frames are ignored until the next game.</summary>
    public void EndGame()
    {
        lock (_gate)
        {
            _session = null;
            _data = null;
            _lines = null;
            _pipeline.Reset();
            sink.Hide();
        }
    }

    public EngineTick OnFrame(FrameView frame, TimeSpan time)
    {
        lock (_gate)
        {
            if (_session is not { } session) return new EngineTick(CaptureSchedule.Next(false), [], null, NoReads);

            if (_map is null || _map.Width != frame.Width || _map.Height != frame.Height)
            {
                // Card positions scale with the frame: history from another size would compare different pixels.
                _map = new ScreenMap(frame.Width, frame.Height);
                _pipeline.Reset();
            }

            var result = _pipeline.Step(frame, _map, time);
            foreach (var pick in result.Picks) session.OnPick(pick.AugmentId);

            if (result.Visible is { } visible && _data is { } data && ocr is not null)
            {
                var advice = Advisor.Advise(data.Stats, _lines, visible.AugmentIds, session.Held, data.NewAugments, clientCatalog.IsNamed);
                sink.Show(visible.Layout, LabelBuilder.Build(lang(), advice, clientCatalog, showSynergy()));
            }
            else
            {
                sink.Hide();
            }

            return new EngineTick(CaptureSchedule.Next(result.CardsLikely), result.Picks, result.Visible, result.GoodReads);
        }
    }
}
