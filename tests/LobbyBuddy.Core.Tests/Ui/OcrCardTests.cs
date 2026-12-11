using LobbyBuddy.Core.Engine;
using LobbyBuddy.Core.Lcu;
using LobbyBuddy.Core.Lobby;
using LobbyBuddy.Core.Localization;
using LobbyBuddy.Core.Ui;

namespace LobbyBuddy.Core.Tests.Ui;

public class OcrCardTests
{
    private static readonly HubSnapshot Disconnected = new(LinkState.Disconnected, null, LobbyState.None,
        new ReadyState(false, "None", false), BenchState.None, new Dictionary<int, string>());

    private static OcrView? Card(string locale, bool available = false, string[]? installed = null, OcrInstallState? install = null)
        => WindowViewBuilder.Build(Disconnected, null, new Settings(), Lang.ZhHans,
            textRecognition: new TextRecognition(locale, available, new HashSet<string>(installed ?? []), install ?? OcrInstallState.Idle)).Ocr;

    private static OcrChoice Choice(OcrView card, string tag) => card.Choices.Single(c => c.Tag == tag);

    [Fact] public void A_missing_client_language_shows_the_card_with_it_selected()
    {
        var card = Card("ko_KR")!;
        Assert.Equal("ko-KR", card.Choices[card.Selected].Tag);
        Assert.Contains("한국어", card.Body);
        Assert.False(card.Busy);
        Assert.Null(card.Note);
    }

    [Fact] public void Without_text_recognition_status_there_is_no_card()
        => Assert.Null(WindowViewBuilder.Build(Disconnected, null, new Settings(), Lang.ZhHans).Ocr);

    [Fact] public void An_available_client_language_shows_no_card() => Assert.Null(Card("ko_KR", available: true));

    [Fact] public void A_client_language_windows_cannot_read_shows_no_card() => Assert.Null(Card("th_TH"));

    [Fact] public void Installed_languages_are_marked()
    {
        var card = Card("ko_KR", installed: ["en-US", "zh-CN"])!;
        Assert.True(Choice(card, "en-US").Installed);
        Assert.True(Choice(card, "zh-CN").Installed);
        Assert.False(Choice(card, "ko-KR").Installed);
        Assert.Equal("日本語", Choice(card, "ja-JP").Text);
    }

    [Fact] public void While_installing_the_button_is_disabled()
    {
        var card = Card("ko_KR", install: new OcrInstallState(OcrInstallPhase.Installing, "ko-KR"))!;
        Assert.True(card.Busy);
        Assert.Contains("한국어", card.Note);
    }

    [Fact] public void Installing_another_language_keeps_the_card_with_a_note()
    {
        var card = Card("ko_KR", installed: ["ja-JP"], install: new OcrInstallState(OcrInstallPhase.Installed, "ja-JP"))!;
        Assert.Contains("日本語", card.Note);
        Assert.True(Choice(card, "ja-JP").Installed);
        Assert.False(card.Busy);
    }

    [Fact] public void A_fresh_install_windows_already_sees_waits_for_the_recheck()
        => Assert.Equal(Strings.T(Lang.ZhHans, "ocr.done", "한국어"),
            Card("ko_KR", installed: ["ko-KR"], install: new OcrInstallState(OcrInstallPhase.Installed, "ko-KR"))!.Note);

    [Fact] public void Windows_asking_for_its_own_restart_says_so()
        => Assert.Equal(Strings.T(Lang.ZhHans, "ocr.reboot"),
            Card("ko_KR", installed: ["ko-KR"], install: new OcrInstallState(OcrInstallPhase.Installed, "ko-KR", 3010))!.Note);

    [Fact] public void Installed_but_still_missing_asks_for_a_restart()
        => Assert.Equal(Strings.T(Lang.ZhHans, "ocr.restart"),
            Card("ko_KR", install: new OcrInstallState(OcrInstallPhase.Installed, "ko-KR"))!.Note);

    [Fact] public void Cancelled_and_failed_say_so()
    {
        Assert.Equal(Strings.T(Lang.ZhHans, "ocr.cancelled"),
            Card("ko_KR", install: new OcrInstallState(OcrInstallPhase.Cancelled, "ko-KR"))!.Note);
        Assert.Contains("0x800F0954",
            Card("ko_KR", install: new OcrInstallState(OcrInstallPhase.Failed, "ko-KR", unchecked((int)0x800F0954)))!.Note);
    }
}
