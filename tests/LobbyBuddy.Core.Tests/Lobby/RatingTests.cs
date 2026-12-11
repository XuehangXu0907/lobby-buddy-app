using System.Text.Json.Nodes;
using LobbyBuddy.Core.Lobby;
using static LobbyBuddy.Core.Tests.Lobby.InteropVectors;

namespace LobbyBuddy.Core.Tests.Lobby;

public class RatingTests
{
    private static JsonNode RatingVectors() => Section("rating");

    private static List<JsonObject> Games(JsonNode section) => [.. section["games"]!.AsArray().Select(g => g!.AsObject())];

    [Fact]
    public void Rating_matches_the_plugin()
    {
        var section = RatingVectors();
        var constants = section["constants"]!;
        Assert.Equal(Rating.MayhemMode, Text(constants["mayhemMode"]));
        Assert.Equal(Rating.MatchedType, Text(constants["matchedType"]));
        Assert.Equal(Rating.RatingGames, constants["ratingGames"]!.GetValue<int>());
        Assert.Equal(Rating.HalfLifeGames, constants["halfLifeGames"]!.GetValue<int>());
        Assert.Equal(Rating.MinGames, constants["minGames"]!.GetValue<int>());
        Assert.Equal(Rating.Neutral, constants["neutral"]!.GetValue<double>());

        var games = Games(section);
        var players = section["players"]!.AsArray();
        // The vectors reach the RATING_GAMES cut and the shrink towards NEUTRAL below MIN_GAMES.
        Assert.Contains(players, p => p!["usable"]!.GetValue<int>() > Rating.RatingGames);
        Assert.Contains(players, p => p!["count"]!.GetValue<int>() is > 0 and < Rating.MinGames);
        foreach (var p in players)
        {
            var result = Rating.PlayerRating(games, Text(p!["puuid"])!);
            Assert.Equal($"{Text(p["puuid"])} {p["count"]!.GetValue<int>()}", $"{Text(p["puuid"])} {result.Count}");
            Assert.Equal(p["rating"]!.GetValue<double>(), result.Rating, 1e-9);
        }

        var none = section["noGames"]!;
        var empty = Rating.PlayerRating(null, "r0");
        Assert.Equal(none["count"]!.GetValue<int>(), empty.Count);
        Assert.Equal(none["rating"]!.GetValue<double>(), empty.Rating, 1e-9);
    }

    [Fact]
    public void GameScore_matches_the_plugin()
    {
        var section = RatingVectors();
        var games = Games(section);
        var scored = 0;
        var dropped = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in section["players"]!.AsArray())
        {
            var puuid = Text(p!["puuid"])!;
            var scores = p["scores"]!.AsArray();
            Assert.Equal(10, scores.Count);
            for (var i = 0; i < scores.Count; i++)
            {
                var actual = Rating.Score(games[i], puuid);
                if (scores[i] is not { } expected)
                {
                    Assert.True(actual is null, $"{puuid} game {i} counts, but not in the plugin");
                    continue;
                }
                Assert.True(actual is not null, $"{puuid} game {i} does not count, but does in the plugin");
                Assert.Equal($"{puuid} game {i}: {Text(expected["dropped"])}", $"{puuid} game {i}: {actual.Dropped}");
                Assert.Equal(expected["score"]!.GetValue<double>(), actual.Score, 1e-9);
                scored++;
                dropped.Add(actual.Dropped);
            }
        }
        Assert.True(scored >= 12);
        Assert.Equal(["cc", "damage", "protect", "taken"], dropped.Order(StringComparer.Ordinal));
    }
}
