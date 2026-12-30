using System.Buffers.Text;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Rush;

public sealed class RushApi(Func<string> server)
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(12) };
    private readonly HttpClient _downloads = new() { Timeout = Timeout.InfiniteTimeSpan };

    public string Token { get; set; } = "";

    // An Internet link changes when the server restarts. Then this asks the server's
    // website for the new one, and answers whether the address changed.
    public Func<Task<bool>>? FindServerAgain { get; set; }
    public event Action<string>? WebsiteSeen;

    public async Task<JsonElement?> SendAsync(HttpMethod method, string path, object? body = null)
    {
        try
        {
            return await SendOnceAsync(method, path, body);
        }
        catch (LauncherException e) when (e.Code == "offline" && FindServerAgain is not null)
        {
            if (!await FindServerAgain()) throw;
        }
        return await SendOnceAsync(method, path, body);
    }

    private async Task<JsonElement?> SendOnceAsync(HttpMethod method, string path, object? body)
    {
        using var request = new HttpRequestMessage(method, server() + path);
        if (Token != "") request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
        if (body is not null) request.Content = JsonContent.Create(body);

        try
        {
            using var response = await _http.SendAsync(request);
            var text = await response.Content.ReadAsStringAsync();
            JsonElement? json = text == "" ? null : JsonDocument.Parse(text).RootElement;

            if (response.IsSuccessStatusCode)
            {
                if (path == "/rush/api/status" && json?.TryGetProperty("website", out var website) == true && website.ValueKind == JsonValueKind.String)
                    WebsiteSeen?.Invoke(website.GetString()!);
                return json;
            }

            if (json is { ValueKind: JsonValueKind.Object } error && error.TryGetProperty("message", out var message))
                throw new LauncherException(message.GetString()!, error.GetProperty("error").GetString()!);

            throw new LauncherException("The Rush server had a problem. Try again in a moment.");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            throw new LauncherException("Can't reach the Rush server. Check that it's running, then try again.", "offline");
        }
    }

    public async Task<Stream> DownloadAsync(string path) => (await OpenAsync(path)).Stream;

    // Also says how big the file is, or 0 when the server doesn't tell.
    public async Task<(Stream Stream, long Size)> OpenAsync(string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, server() + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);

        try
        {
            var response = await _downloads.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadAsStreamAsync(), response.Content.Headers.ContentLength ?? 0);
        }
        catch (HttpRequestException)
        {
            throw new LauncherException("The update couldn't be downloaded. Check your internet connection, then try again.", "offline");
        }
    }

    // Opens the website in the browser and waits for it to send the player back.
    public async Task SignInAsync(CancellationToken cancel)
    {
        await SendAsync(HttpMethod.Get, "/rush/api/status"); // fail here, not in a dead browser tab

        var verifier = RandomText();
        var state = RandomText();
        var challenge = Base64Url.EncodeToString(SHA256.HashData(Encoding.UTF8.GetBytes(verifier)));

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        MainWindow.OpenInBrowser($"{server()}/?port={port}&state={state}&challenge={challenge}");

        var code = await WaitForCodeAsync(listener, state, cancel);
        var result = await SendAsync(HttpMethod.Post, "/rush/api/launcher/token", new { code, verifier });

        Token = result!.Value.GetProperty("token").GetString()!;
    }

    private static string RandomText() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    private static async Task<string> WaitForCodeAsync(TcpListener listener, string state, CancellationToken cancel)
    {
        while (true)
        {
            using var client = await listener.AcceptTcpClientAsync(cancel);
            await using var stream = client.GetStream();

            // Browsers open spare connections that stay silent, so don't wait long.
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));

            string? line;
            try
            {
                line = await new StreamReader(stream).ReadLineAsync(timeout.Token);
            }
            catch (Exception e) when (e is OperationCanceledException or IOException)
            {
                cancel.ThrowIfCancellationRequested();
                continue;
            }

            const string callback = "/callback?";
            var target = line?.Split(' ').ElementAtOrDefault(1) ?? "";
            var query = target.StartsWith(callback) ? ParseQuery(target[callback.Length..]) : [];
            var accepted = query.GetValueOrDefault("state") == state && query.ContainsKey("code");

            var page = accepted ? DonePage : "Not found";
            var response = $"HTTP/1.1 {(accepted ? "200 OK" : "404 Not Found")}\r\n" +
                           "Content-Type: text/html; charset=utf-8\r\n" +
                           $"Content-Length: {Encoding.UTF8.GetByteCount(page)}\r\n" +
                           $"Connection: close\r\n\r\n{page}";
            await stream.WriteAsync(Encoding.UTF8.GetBytes(response), cancel);

            if (accepted) return query["code"];
        }
    }

    private static Dictionary<string, string> ParseQuery(string query) =>
        query.Split('&')
            .Select(pair => pair.Split('=', 2))
            .Where(pair => pair.Length == 2)
            .GroupBy(pair => pair[0])
            .ToDictionary(group => group.Key, group => Uri.UnescapeDataString(group.First()[1]));

    private const string DonePage = """
        <!doctype html><html lang="en"><meta charset="utf-8"><title>Rush: signed in</title>
        <style>
        body{margin:0;min-height:100vh;display:grid;place-content:center;padding:2rem;box-sizing:border-box;
        background:linear-gradient(135deg,#32077b 10%,#4a0bb7 40% 62%,#280662);color:#fff;font:1.1rem/1.5 system-ui}
        h1{margin:0;font-size:2.6rem;letter-spacing:-.03em}p{color:#cfb3ff}
        </style>
        <main><h1>You're signed in</h1><p>Go back to the Rush launcher. You can close this tab.</p></main></html>
        """;
}
