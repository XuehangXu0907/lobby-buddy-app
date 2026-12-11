using System.Text;
using System.Text.Json.Nodes;
using LobbyBuddy.Core.Lcu;

namespace LobbyBuddy.Core.Tests.Lcu;

public class LcuRecordTests
{
    [Fact]
    public void A_response_prints_its_status_and_size_but_not_its_body()
    {
        const string secret = "entitlement-SECRET-7Q";
        var body = Encoding.UTF8.GetBytes($"{{\"accessToken\":\"{secret}\"}}");
        var response = new LcuResponse(200, body);

        Assert.Equal($"LcuResponse {{ Status = 200, Body = {body.Length} bytes }}", response.ToString());
        Assert.DoesNotContain(secret, $"{response}");
        Assert.DoesNotContain(secret, $"{new { Answer = response }}");
    }

    [Fact]
    public void An_event_prints_its_type_but_not_its_uri_or_data()
    {
        // A uri can name a player: a conversation id, or a summoner by puuid.
        const string puuid = "8d1f3c2a-puuid-SECRET";
        var chat = new LcuEvent($"/lol-chat/v1/conversations/{puuid}@pvp.net/messages/m1", "Create", JsonNode.Parse("{\"body\":\"secret chat text\"}"));
        var summoner = new LcuEvent($"/lol-summoner/v2/summoners/puuid/{puuid}", "Update", null);

        Assert.Equal("LcuEvent { EventType = Create }", chat.ToString());
        Assert.Equal("LcuEvent { EventType = Update }", summoner.ToString());
        foreach (var text in new[] { $"{new { Event = chat }}", $"{new { Event = summoner }}" })
        {
            Assert.DoesNotContain(puuid, text, StringComparison.Ordinal);
            Assert.DoesNotContain("secret", text, StringComparison.Ordinal);
        }
    }
}
