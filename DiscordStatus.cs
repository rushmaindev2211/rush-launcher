using System.Buffers.Binary;
using System.IO;
using System.IO.Pipes;
using System.Text.Json;

namespace Rush;

// Details and State are the two lines under the name. Team adds "(1 of 2)" to State.
public sealed record DiscordActivity(string Details, string State, int Team, string Picture, string PictureText, string Link);

// Shows "Playing Rush" in the player's Discord while the game runs. Discord listens
// on a pipe on this PC, and removes the status by itself when the pipe closes.
// https://discord.com/developers/docs/topics/rpc
public sealed class DiscordStatus : IAsyncDisposable
{
    // Rush's app in the Discord developer portal. Everyone may know it.
    private const string AppId = "1586343227408253026";

    private const int Handshake = 0, Frame = 1, Closed = 2;
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(15); // Discord ignores faster changes

    // Discord's last answer, to see why a status doesn't show.
    private static readonly string AnswerFile = Path.Combine(Storage.Folder, "discord-status.txt");

    private readonly string _party = Guid.NewGuid().ToString("N");
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _task;

    // Asks for the activity again and again, because it changes when a match starts.
    public DiscordStatus(int gameId, Func<Task<DiscordActivity>> activity) => _task = RunAsync(gameId, activity);

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _task;
        _stop.Dispose();
    }

    private async Task RunAsync(int gameId, Func<Task<DiscordActivity>> activity)
    {
        var started = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        NamedPipeClientStream? pipe = null;
        DiscordActivity? shown = null;
        try
        {
            while (true)
            {
                try
                {
                    if (pipe is null)
                    {
                        pipe = await ConnectAsync(_stop.Token);
                        shown = null;
                    }

                    var now = await activity();
                    if (now != shown)
                    {
                        await SendAsync(pipe, Frame, Command(gameId, started, _party, now), _stop.Token);
                        shown = now;
                    }
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    // Discord isn't open, or was closed, or said no. Try again from the start.
                    if (pipe is not null) await pipe.DisposeAsync();
                    pipe = null;
                    Remember($"{DateTime.Now:HH:mm:ss} {e.GetType().Name}: {e.Message}");
                }
                await Task.Delay(Every, _stop.Token);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (pipe is not null) await pipe.DisposeAsync();
        }
    }

    private static void Remember(string text)
    {
        try { File.WriteAllText(AnswerFile, text); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static object Command(int gameId, long started, string party, DiscordActivity activity) => new
    {
        cmd = "SET_ACTIVITY",
        nonce = Guid.NewGuid().ToString(),
        args = new
        {
            pid = gameId,
            activity = new
            {
                name = "Rush", // without it Discord shows the name of the app in its developer portal
                details = activity.Details,
                state = activity.State,
                timestamps = new { start = started },
                party = new { id = party, size = new[] { 1, Math.Max(1, activity.Team) } },
                assets = activity.Picture == "" ? null : new { large_image = activity.Picture, large_text = activity.PictureText },
                buttons = activity.Link == "" ? null : new[] { new { label = "Join Rush", url = activity.Link } }
            }
        }
    };

    // Several copies of Discord can be open, each with its own number.
    private static async Task<NamedPipeClientStream> ConnectAsync(CancellationToken stop)
    {
        for (var number = 0; ; number++)
        {
            var pipe = new NamedPipeClientStream(".", $"discord-ipc-{number}", PipeDirection.InOut, PipeOptions.Asynchronous);
            try
            {
                await pipe.ConnectAsync(200, stop);
                await SendAsync(pipe, Handshake, new { v = 1, client_id = AppId }, stop);
                return pipe;
            }
            catch (Exception e)
            {
                await pipe.DisposeAsync();
                if (e is not (IOException or TimeoutException) || number == 9) throw;
            }
        }
    }

    // Every message is a kind and a length, then JSON. Discord answers each one.
    private static async Task SendAsync(NamedPipeClientStream pipe, int kind, object message, CancellationToken stop)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(message, new JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull });
        var data = new byte[8 + json.Length];
        BinaryPrimitives.WriteInt32LittleEndian(data, kind);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), json.Length);
        json.CopyTo(data, 8);
        await pipe.WriteAsync(data, stop);

        var head = new byte[8];
        await pipe.ReadExactlyAsync(head, stop);
        var length = BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(4));
        if (length is < 0 or > 65536) throw new InvalidDataException("Unexpected answer from Discord.");
        var answer = new byte[length];
        await pipe.ReadExactlyAsync(answer, stop);

        if (BinaryPrimitives.ReadInt32LittleEndian(head) == Closed) throw new IOException("Discord closed the connection.");

        // Discord says ERROR, with a reason, when it doesn't like the status.
        var text = System.Text.Encoding.UTF8.GetString(answer);
        if (kind == Frame) Remember($"{DateTime.Now:HH:mm:ss} {text}");
        if (text.Contains("\"evt\":\"ERROR\"")) throw new InvalidDataException("Discord refused the status: " + text);
    }
}
