using LobbyBuddy.Core.Advice;
using LobbyBuddy.Core.Resg;

namespace LobbyBuddy.Core.Tests.Advice;

public class VersionChoiceTests
{
    private static readonly VersionInfo[] Versions =
    [
        new("16.23", new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero)),
        new("16.24", new DateTimeOffset(2026, 12, 10, 0, 0, 0, TimeSpan.Zero)),
    ];

    [Theory] [InlineData(25000, "16.24")] [InlineData(20000, "16.24")] [InlineData(19999, "16.23")] [InlineData(null, "16.23")]
    public void Choose_waits_for_20000_games(int? games, string expected)
        => Assert.Equal(expected, VersionChoice.Choose(Versions, v => v == "16.24" ? games : 90000));

    [Fact] public void Single_version_is_used_even_when_thin()
        => Assert.Equal("16.24", VersionChoice.Choose([Versions[1]], _ => 5));

    [Fact] public void Empty_list_gives_null() => Assert.Null(VersionChoice.Choose([], _ => 1));
}
