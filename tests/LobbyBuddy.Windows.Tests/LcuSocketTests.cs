using System.IO.Pipes;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using LobbyBuddy.Core.Lcu;
using LobbyBuddy.Windows.League;

namespace LobbyBuddy.Windows.Tests;

public class LcuSocketTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

    private sealed class RefusingHandler(HttpStatusCode status) : HttpMessageHandler
    {
        public string? Uri { get; private set; }
        public string? Authorization { get; private set; }
        public string? SubProtocol { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Uri = request.RequestUri!.ToString();
            Authorization = request.Headers.TryGetValues("Authorization", out var auth) ? string.Join(",", auth) : null;
            SubProtocol = request.Headers.TryGetValues("Sec-WebSocket-Protocol", out var protocol) ? string.Join(",", protocol) : null;
            return Task.FromResult(new HttpResponseMessage(status));
        }
    }

    private static WebSocketCreationOptions Options(bool isServer)
        => new() { IsServer = isServer, SubProtocol = "wamp", KeepAliveInterval = TimeSpan.Zero };

    private static async Task<string> ReceiveTextAsync(WebSocket socket, CancellationToken ct)
    {
        var buffer = new byte[256];
        using var message = new MemoryStream();
        while (true)
        {
            var result = await socket.ReceiveAsync(buffer.AsMemory(), ct);
            message.Write(buffer, 0, result.Count);
            if (result.EndOfMessage) return Encoding.UTF8.GetString(message.ToArray());
        }
    }

    private static ValueTask SendTextAsync(WebSocket socket, string text, CancellationToken ct)
        => socket.SendAsync(Encoding.UTF8.GetBytes(text).AsMemory(), WebSocketMessageType.Text, true, ct);

    [Fact]
    public async Task Socket_pump_subscribes_and_reports_events_until_close()
    {
        var ct = TestContext.Current.CancellationToken;
        var name = "lobby-buddy-test-" + Guid.NewGuid().ToString("N");
        await using var serverPipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        await using var clientPipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await Task.WhenAll(serverPipe.WaitForConnectionAsync(ct), clientPipe.ConnectAsync(ct)).WaitAsync(Limit, ct);
        using var server = WebSocket.CreateFromStream(serverPipe, Options(isServer: true));
        using var client = WebSocket.CreateFromStream(clientPipe, Options(isServer: false));

        var events = new List<LcuEvent>();
        var pump = LcuSocket.PumpAsync(client, ["OnJsonApiEvent_lol-lobby_v2_lobby", "OnJsonApiEvent_lol-chat_v1_conversations"],
            e =>
            {
                lock (events) events.Add(e);
                return Task.CompletedTask;
            }, ct);

        Assert.Equal("[5,\"OnJsonApiEvent_lol-lobby_v2_lobby\"]", await ReceiveTextAsync(server, ct).WaitAsync(Limit, ct));
        Assert.Equal("[5,\"OnJsonApiEvent_lol-chat_v1_conversations\"]", await ReceiveTextAsync(server, ct).WaitAsync(Limit, ct));

        // One event in three frames, the last cut inside a multi-byte character.
        var lobby = Encoding.UTF8.GetBytes("[8,\"OnJsonApiEvent_lol-lobby_v2_lobby\",{\"data\":{\"name\":\"一队\"},\"eventType\":\"Update\",\"uri\":\"/lol-lobby/v2/lobby\"}]");
        var cut = Array.IndexOf(lobby, (byte)0xE4) + 1;
        await server.SendAsync(lobby.AsMemory(0, 10), WebSocketMessageType.Text, false, ct);
        await server.SendAsync(lobby.AsMemory(10, cut - 10), WebSocketMessageType.Text, false, ct);
        await server.SendAsync(lobby.AsMemory(cut), WebSocketMessageType.Text, true, ct);
        await SendTextAsync(server, "[0,\"session\",1,\"server\"]", ct); // the welcome frame is not an event
        await server.SendAsync(new byte[] { 1, 2, 3 }, WebSocketMessageType.Binary, true, ct);
        await SendTextAsync(server, "[8,\"OnJsonApiEvent_lol-chat_v1_conversations\",{\"data\":null,\"eventType\":\"Delete\",\"uri\":\"/lol-chat/v1/conversations/c1\"}]", ct);
        await server.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "closing", ct);

        await pump.WaitAsync(Limit, ct); // returns on the close frame
        Assert.Equal(2, events.Count);
        Assert.Equal(("/lol-lobby/v2/lobby", "Update"), (events[0].Uri, events[0].EventType));
        Assert.Equal("一队", events[0].Data!["name"]!.GetValue<string>());
        Assert.Equal(new LcuEvent("/lol-chat/v1/conversations/c1", "Delete", null), events[1]);
    }

    [Fact]
    public async Task Socket_connects_to_the_client_with_basic_auth_and_wamp()
    {
        var ct = TestContext.Current.CancellationToken;
        var handler = new RefusingHandler(HttpStatusCode.Unauthorized);
        var socket = new LcuSocket(5555, "tok-en", new HttpMessageInvoker(handler));

        await Assert.ThrowsAsync<WebSocketException>(() => socket.RunAsync(["OnJsonApiEvent_x"], _ => Task.CompletedTask, ct));
        Assert.Equal("wss://127.0.0.1:5555/", handler.Uri);
        Assert.Equal("Basic " + Convert.ToBase64String(Encoding.ASCII.GetBytes("riot:tok-en")), handler.Authorization);
        Assert.Equal("wamp", handler.SubProtocol);
    }
}
