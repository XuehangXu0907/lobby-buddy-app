using LobbyBuddy.Core.Data;
using LobbyBuddy.Core.Localization;
using LobbyBuddy.Core.Resg;

namespace LobbyBuddy.Core.Tests.Localization;

public class TrayLinesTests
{
    [Fact]
    public void Statistics_line_says_which_version_or_why_there_is_none()
    {
        Assert.Null(TrayLines.Statistics(Lang.En, lookupDone: false, "Irelia", null, lookupFailed: false));
        Assert.Equal("Irelia: version 16.24", TrayLines.Statistics(Lang.En, true, "Irelia", "16.24", false));
        Assert.Equal("No statistics available", TrayLines.Statistics(Lang.En, true, "Irelia", null, true));
        Assert.Equal("还没有统计数据：刀锋舞者", TrayLines.Statistics(Lang.ZhHans, true, "刀锋舞者", null, false));
        Assert.Equal("No statistics yet: ?", TrayLines.Statistics(Lang.En, true, null, null, false));
    }

    [Fact]
    public void Data_line_shows_the_newest_versions_collection_day_not_the_refresh_time()
    {
        var older = new VersionInfo("16.23", new DateTimeOffset(2026, 12, 8, 19, 6, 0, TimeSpan.Zero));
        var newer = new VersionInfo("16.24", new DateTimeOffset(2026, 12, 10, 10, 35, 0, TimeSpan.Zero));
        var refreshed = new DateTimeOffset(2026, 12, 12, 9, 0, 0, TimeSpan.Zero);
        Assert.Equal("Data: resg.top, updated 2026-12-10", TrayLines.Data(Lang.En, new StoreStatus([older, newer], refreshed, null)));
        Assert.Equal("Data: resg.top, updated 2026-12-10", TrayLines.Data(Lang.En, new StoreStatus([newer, older], refreshed, "late error")));
        Assert.Equal("No statistics available", TrayLines.Data(Lang.En, new StoreStatus([], null, "down")));
        Assert.Null(TrayLines.Data(Lang.En, new StoreStatus([], null, null)));
    }
}
