using LobbyBuddy.Core.Localization;

namespace LobbyBuddy.Core.Ui;

/// <summary>Which switch a <see cref="Toggle"/> stands for.</summary>
public enum ToggleKey { AutoSwitch, AutoAccept, SwitchPrompt, BringToFront, Labels, Synergy, HandOver }

/// <summary>One switch: its title, its state and a one-line description under the title.</summary>
public sealed record Toggle(ToggleKey Key, string Text, bool On, string? Description);

/// <summary>
/// The shuffled teams before they are posted. <paramref name="Me"/> is the player's own name as it appears in a team
/// list, drawn highlighted; null until the player's own name is read.
/// </summary>
public sealed record PreviewView(string Team1Title, IReadOnlyList<string> Team1, string Team2Title, IReadOnlyList<string> Team2,
    string? Note, string Confirm, string Cancel, bool ConfirmEnabled, string? Me = null);

public sealed record LobbyView(string Title, string Shuffle, bool ShuffleEnabled, PreviewView? Preview,
    string? BelongLine, string Switch, bool SwitchEnabled, IReadOnlyList<string> Notes);

public sealed record ReadyView(string Title, string? Line, string Decline);

/// <summary>How a win rate is coloured, as in the plugin: High at 52 % or more, Low below 48 %, Normal between.</summary>
public enum RateTone { Normal, High, Low }

/// <summary>A champion's win rate ("53.1%"), its colour, and the tooltip with the pick rate, patch and data date.</summary>
public sealed record RateView(string Text, RateTone Tone, string Tooltip);

/// <summary>A bench champion; <paramref name="Rate"/> only in ARAM Mayhem with rates for that champion.</summary>
public sealed record BenchItem(int ChampionId, string Name, RateView? Rate = null);

/// <summary>
/// The bench card. With champion rates (ARAM Mayhem only): <paramref name="Own"/> names the player's own champion and
/// <paramref name="OwnRate"/> is its rate (both null when it has none), and <paramref name="Credit"/> credits the data.
/// </summary>
public sealed record BenchView(string Title, IReadOnlyList<BenchItem> Items, string? Line, string? Own = null,
    RateView? OwnRate = null, string? Credit = null);

/// <summary>One entry of the language list; a null <paramref name="Code"/> means "same as the client".</summary>
public sealed record LanguageChoice(string? Code, string Text);

/// <summary>The offer to hand the duplicate tools over to the Lobby Buddy Pengu plugin, with its two buttons.</summary>
public sealed record OfferView(string Title, string Body, string Accept, string Decline);

/// <summary>
/// Shown instead of the lobby, ready-check and bench sections while handed over: what the plugin provides, and which of
/// its switches (off by default) to turn on in the client.
/// </summary>
public sealed record HandedOverView(string Line, string Hint);

/// <summary>
/// Everything the window shows, as plain text and flags; <paramref name="Lang"/> is the language of the texts.
/// <paramref name="Minimize"/> and <paramref name="Close"/> name the title bar's icon buttons. <paramref name="IdleText"/>
/// is set exactly when none of <paramref name="Lobby"/>, <paramref name="Ready"/>, <paramref name="Bench"/> and
/// <paramref name="HandedOver"/> is. <paramref name="Switches"/> holds every switch, in the order the window shows them.
/// <paramref name="Offer"/> is set while the Pengu plugin runs and the user has not decided about handing over.
/// </summary>
public sealed record WindowView(string Title, string AppName, string Minimize, string Close,
    string Status, bool Connected,
    string? DataLine, LobbyView? Lobby, ReadyView? Ready, BenchView? Bench, string? IdleText,
    string SwitchesTitle, IReadOnlyList<Toggle> Switches,
    string LanguageLabel, IReadOnlyList<LanguageChoice> Languages, int LanguageIndex, Lang Lang,
    OfferView? Offer = null, HandedOverView? HandedOver = null);
