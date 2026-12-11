using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using LobbyBuddy.Core.Lcu;

namespace LobbyBuddy.Windows.League;

/// <summary>
/// The League client's event socket: <c>wss://127.0.0.1:&lt;port&gt;/</c> with the WAMP subprotocol and the client's
/// basic auth. The token stays in this object: it is never logged and never put in a message.
/// </summary>
public sealed class LcuSocket : ILcuEventSocket
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(15);

    private readonly int _port;
    private readonly string _token;
    private readonly HttpMessageInvoker? _invoker;

    public LcuSocket(int port, string token) : this(port, token, null) { }

    /// <summary>With <paramref name="invoker"/>, the opening handshake goes through it instead of the network (tests).</summary>
    internal LcuSocket(int port, string token, HttpMessageInvoker? invoker)
    {
        _port = port;
        _token = token;
        _invoker = invoker;
    }

    public async Task RunAsync(IReadOnlyList<string> eventNames, Func<LcuEvent, Task> onEvent, CancellationToken ct)
    {
        using var socket = new ClientWebSocket();
        socket.Options.AddSubProtocol("wamp");
        socket.Options.SetRequestHeader("Authorization", "Basic " + Convert.ToBase64String(Encoding.ASCII.GetBytes("riot:" + _token)));
        // The client's certificate is self-signed. Its errors are accepted for this one connection, which only ever
        // goes to 127.0.0.1 (a custom invoker brings its own certificate handling).
        if (_invoker is null) socket.Options.RemoteCertificateValidationCallback = static (_, _, _, _) => true;

        var uri = new Uri(string.Create(CultureInfo.InvariantCulture, $"wss://127.0.0.1:{_port}/"));
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            timeout.CancelAfter(ConnectTimeout);
            try { await socket.ConnectAsync(uri, _invoker, timeout.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new TimeoutException("The League client's event socket did not open within 15 s.");
            }
        }
        await PumpAsync(socket, eventNames, onEvent, ct);
    }

    /// <summary>
    /// Sends one subscribe frame per name, then reports each event until the client closes the socket.
    /// A message may come in several frames; frames that are not events are skipped.
    /// </summary>
    internal static async Task PumpAsync(WebSocket socket, IReadOnlyList<string> eventNames, Func<LcuEvent, Task> onEvent, CancellationToken ct)
    {
        foreach (var name in eventNames)
            await socket.SendAsync(Encoding.UTF8.GetBytes(Wamp.Subscribe(name)), WebSocketMessageType.Text, true, ct);

        var buffer = new byte[16 * 1024];
        using var message = new MemoryStream();
        while (true)
        {
            var result = await socket.ReceiveAsync(buffer.AsMemory(), ct);
            if (result.MessageType == WebSocketMessageType.Close) return;
            message.Write(buffer, 0, result.Count);
            if (!result.EndOfMessage) continue;

            if (result.MessageType == WebSocketMessageType.Text
                && Wamp.TryParse(Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length)) is { } e)
                await onEvent(e);
            message.SetLength(0);
        }
    }

    public override string ToString() => nameof(LcuSocket);
}
