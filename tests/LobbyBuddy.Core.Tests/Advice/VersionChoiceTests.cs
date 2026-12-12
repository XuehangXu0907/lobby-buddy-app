using System.Globalization;
using LobbyBuddy.Core.Advice;
using LobbyBuddy.Core.Resg;

namespace LobbyBuddy.Core.Tests.Advice;

public class VersionChoiceTests
{
    // resg's last collections: 16.24 began when 16.23 stopped growing (2026-12-08 19:06 UTC).
    private static readonly VersionInfo V22 = new("16.22", At("2026-11-17T21:10:37Z"));
    private static readonly VersionInfo V23 = new("16.23", At("2026-12-08T19:06:07Z"));
    private static readonly VersionInfo V24 = new("16.24", At("2026-12-11T10:31:50Z"));

    private static DateTimeOffset At(string utc) => DateTimeOffset.Parse(utc, CultureInfo.InvariantCulture);

    [Theory]
    [InlineData("2026-12-11T10:31:50Z", "16.23")]
    [InlineData("2026-12-14T19:06:06Z", "16.23")]
    [InlineData("2026-12-14T19:06:07Z", "16.24")]
    [InlineData("2026-12-30T00:00:00Z", "16.24")]
    public void The_newest_version_is_used_from_its_seventh_day(string now, string expected)
        => Assert.Equal(expected, VersionChoice.Choose([V22, V24, V23], At(now)));

    [Theory]
    [InlineData("2026-12-15T02:06:59Z", "16.23")]
    [InlineData("2026-12-15T02:07:00Z", "16.24")]
    public void A_new_version_first_seen_before_the_old_one_stopped_counts_from_its_first_sighting(string now, string expected)
    {
        // 16.23 still grew after the mirror first found 16.24 (2026-12-09 02:07).
        VersionInfo old = new("16.23", At("2026-12-14T12:00:00Z")), next = new("16.24", At("2026-12-14T18:00:00Z"));
        Assert.Equal(expected, VersionChoice.Choose([next, old], At(now), v => v == "16.24" ? At("2026-12-09T02:07:00Z") : null));
    }

    [Fact]
    public void A_first_sighting_after_the_old_version_stopped_changes_nothing()
        => Assert.Equal("16.23", VersionChoice.Choose([V24, V23], At("2026-12-14T19:06:06Z"), _ => At("2026-12-10T02:07:00Z")));

    [Fact] public void Single_version_is_used_at_once() => Assert.Equal("16.24", VersionChoice.Choose([V24], V24.CollectedAt));

    [Fact] public void Empty_list_gives_null() => Assert.Null(VersionChoice.Choose([], V24.CollectedAt));
}
