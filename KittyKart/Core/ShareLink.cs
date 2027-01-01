using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace KittyKart.Core;

/// <param name="Text">A message, or null when the connection ended.</param>
/// <param name="CloseCode">Why the server ended it, if it said.</param>
public sealed record LinkEvent(string? Text, int? CloseCode = null);

public interface IShareLink : IDisposable
{
    bool TryReceive(out LinkEvent next);

    /// <summary>Dropped when offline. The list sends what matters again after reconnecting.</summary>
    void Send(string text);
}

/// <summary>Addresses on the sharing server.</summary>
public static class ShareServer
{
    public const string Address = "https://kittykart-relay.lootkitty.workers.dev";
    private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
    private const int CodeLength = 8;

    /// <summary>Forgives lower case, spaces and dashes. Null when it can't be a code.</summary>
    public static string? CleanCode(string typed)
    {
        var code = new string(typed.Where(c => !char.IsWhiteSpace(c) && c != '-').Select(char.ToUpperInvariant).ToArray());
        return code.Length == CodeLength && code.All(Alphabet.Contains) ? code : null;
    }

    public static string Pretty(string code) => code.Length == CodeLength ? $"{code[..4]}-{code[4..]}" : code;

    public static Uri Socket(string server, string code) => new($"{(server.StartsWith("https:", StringComparison.Ordinal) ? "wss" : "ws")}{server[server.IndexOf(':')..]}/v1/lists/{code}/ws");

    public static async Task<string> CreateAsync(string server, CancellationToken stop)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        using var reply = await http.PostAsync($"{server}/v1/lists", null, stop).ConfigureAwait(false);
        reply.EnsureSuccessStatusCode();
        using var body = JsonDocument.Parse(await reply.Content.ReadAsStringAsync(stop).ConfigureAwait(false));
        return CleanCode(body.RootElement.GetProperty("code").GetString() ?? "") ?? throw new InvalidDataException("The server sent a bad code.");
    }
}

/// <summary>Keeps a connection to the shared list open in the background, and says hello again whenever it comes back.</summary>
public sealed class ShareLink : IShareLink
{
    private const int LongestMessage = 4 * 1024 * 1024;
    private static readonly TimeSpan PingEvery = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan DeadAfter = TimeSpan.FromSeconds(90);
    private static readonly int[] RetrySeconds = [2, 5, 10, 20, 40, 60];

    private readonly Uri address;
    private readonly string hello;
    private readonly bool staysAway;
    private readonly CancellationTokenSource stop = new();
    private readonly ConcurrentQueue<LinkEvent> inbox = new();
    private volatile Channel<string>? outbox;
    private volatile bool disposed;

    /// <param name="staysAway">Don't come back once the server has said goodbye.</param>
    public ShareLink(Uri address, string hello, bool staysAway = false)
    {
        (this.address, this.hello, this.staysAway) = (address, hello, staysAway);
        _ = Task.Run(this.Run);
    }

    /// <summary>The codes the server uses after a player leaves, and when it turns somebody away.</summary>
    public static bool SaidGoodbye(int? closeCode) => closeCode is 1000 or 4001;

    public bool TryReceive(out LinkEvent next) => this.inbox.TryDequeue(out next!);

    public void Send(string text) => this.outbox?.Writer.TryWrite(text);

    /// <summary>
    /// What's already been sent, such as a goodbye, still gets a moment to go out. Without a connection it's over at once,
    /// because saying hello after leaving would put the player back on the list.
    /// </summary>
    public void Dispose()
    {
        this.disposed = true;
        if (this.outbox is { } open)
        {
            open.Writer.TryComplete();
            this.stop.CancelAfter(TimeSpan.FromSeconds(1));
        }
        else
        {
            this.stop.Cancel();
        }
    }

    private async Task Run()
    {
        var failures = 0;
        while (!this.stop.IsCancellationRequested)
        {
            using var socket = new ClientWebSocket();
            using var ended = CancellationTokenSource.CreateLinkedTokenSource(this.stop.Token);
            var heard = false;
            try
            {
                using (var tooLong = CancellationTokenSource.CreateLinkedTokenSource(ended.Token))
                {
                    tooLong.CancelAfter(TimeSpan.FromSeconds(20));
                    await socket.ConnectAsync(this.address, tooLong.Token).ConfigureAwait(false);
                }

                var channel = Channel.CreateBounded<string>(200);
                channel.Writer.TryWrite(this.hello);
                this.outbox = channel;
                if (this.disposed) return;
                var sending = this.SendAll(socket, channel.Reader, ended);
                try
                {
                    while (await Receive(socket, ended.Token).ConfigureAwait(false) is { } text)
                    {
                        heard = true;
                        if (text != "pong") this.inbox.Enqueue(new LinkEvent(text));
                    }
                }
                finally
                {
                    this.outbox = null;
                    await ended.CancelAsync().ConfigureAwait(false);
                    await sending.ConfigureAwait(false);
                }
            }
            catch (Exception)
            {
                // Offline, most likely. Whatever it was, trying again below beats going quiet for good.
            }

            this.inbox.Enqueue(new LinkEvent(null, (int?)socket.CloseStatus));
            if (this.staysAway && SaidGoodbye((int?)socket.CloseStatus)) return;
            failures = heard ? 0 : failures + 1;
            var wait = RetrySeconds[Math.Min(failures, RetrySeconds.Length - 1)];
            try
            {
                // A little randomness keeps everybody from coming back at the same instant.
                await Task.Delay(TimeSpan.FromSeconds(wait * (0.75 + (Random.Shared.NextDouble() / 2))), this.stop.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task SendAll(ClientWebSocket socket, ChannelReader<string> outgoing, CancellationTokenSource ended)
    {
        try
        {
            while (true)
            {
                using var ping = CancellationTokenSource.CreateLinkedTokenSource(ended.Token);
                ping.CancelAfter(PingEvery);
                string text;
                try
                {
                    text = await outgoing.ReadAsync(ping.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!ended.IsCancellationRequested)
                {
                    text = "ping";
                }

                await socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, ended.Token).ConfigureAwait(false);
            }
        }
        catch (ChannelClosedException)
        {
            // Disposed, with everything sent.
            try
            {
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, ended.Token).ConfigureAwait(false);
            }
            catch (Exception e) when (e is WebSocketException or OperationCanceledException or IOException)
            {
                // Closed either way.
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or IOException)
        {
            await ended.CancelAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Null when the server closed the connection.</summary>
    private static async Task<string?> Receive(ClientWebSocket socket, CancellationToken ended)
    {
        using var quiet = CancellationTokenSource.CreateLinkedTokenSource(ended);
        quiet.CancelAfter(DeadAfter);
        using var message = new MemoryStream();
        var buffer = new byte[16 * 1024];
        while (true)
        {
            var part = await socket.ReceiveAsync(buffer.AsMemory(), quiet.Token).ConfigureAwait(false);
            if (part.MessageType == WebSocketMessageType.Close) return null;
            message.Write(buffer, 0, part.Count);
            if (message.Length > LongestMessage) throw new InvalidDataException("Message too long");
            if (part.EndOfMessage) return Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);
        }
    }
}
