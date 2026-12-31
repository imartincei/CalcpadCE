using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Calcpad.Core;
using Calcpad.Server.Services.S3;

namespace Calcpad.Tests;

internal static class S3RemoteTestLogs
{
    // Before FileLogger first reads it, so tests never touch the real logs
    [ModuleInitializer]
    internal static void Redirect()
    {
        Environment.SetEnvironmentVariable(
            "CALCPAD_LOG_DIR", Path.Combine(Path.GetTempPath(), "calcpad-test-logs", "logs"));
        // Nor the real working copies
        Environment.SetEnvironmentVariable(
            S3WorkingCopies.FolderVariable, Path.Combine(Path.GetTempPath(), "calcpad-test-checkouts"));
    }
}

internal sealed record FakeRequest(string Method, string RawUrl, System.Collections.Specialized.NameValueCollection Headers, byte[] Body);

internal sealed class FakeResponse(int status = 200, byte[] body = null)
{
    public int Status => status;
    public byte[] Body => body ?? [];
    public string ContentType { get; init; } = "application/octet-stream";
    public Dictionary<string, string> Headers { get; } = [];
    /// <summary>Sends the body in this many pieces, pausing before each.</summary>
    public (int Pieces, TimeSpan Pause) Trickle { get; init; }
}

internal sealed class FakeS3Server : IDisposable
{
    private readonly HttpListener _listener = new();

    public FakeS3Server()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        Url = new Uri($"http://127.0.0.1:{port}/");
        _listener.Prefixes.Add(Url.ToString());
        _listener.Start();
        _ = Task.Run(Serve);
    }

    public Uri Url { get; }
    public Guid Id { get; } = Guid.NewGuid();
    public List<FakeRequest> Requests { get; } = [];
    public Func<FakeRequest, FakeResponse> Handle { get; set; } = _ => new(404);

    private async Task Serve()
    {
        while (_listener.IsListening)
        {
            try
            {
                var context = await _listener.GetContextAsync();
                using var body = new MemoryStream();
                await context.Request.InputStream.CopyToAsync(body);
                var request = new FakeRequest(context.Request.HttpMethod, context.Request.RawUrl!,
                    new(context.Request.Headers), body.ToArray());
                lock (Requests)
                    Requests.Add(request);

                var reply = Handle(request);
                context.Response.StatusCode = reply.Status;
                context.Response.ContentType = reply.ContentType;
                foreach (var (name, value) in reply.Headers)
                    context.Response.Headers[name] = value;
                if (reply.Status is not (204 or 304))
                {
                    context.Response.ContentLength64 = reply.Body.Length;
                    var pieces = Math.Max(1, reply.Trickle.Pieces);
                    var size = (reply.Body.Length + pieces - 1) / pieces;
                    foreach (var piece in reply.Body.Chunk(Math.Max(1, size)))
                    {
                        await Task.Delay(reply.Trickle.Pause);
                        await context.Response.OutputStream.WriteAsync(piece);
                        await context.Response.OutputStream.FlushAsync();
                    }
                }
                context.Response.Close();
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException or IOException)
            {
            }
        }
    }

    public void Dispose() => _listener.Close();
}

internal sealed class FakeTime : TimeProvider
{
    private long _ticks = TimeSpan.TicksPerDay;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => Interlocked.Read(ref _ticks);
    public void Advance(TimeSpan by) => Interlocked.Add(ref _ticks, by.Ticks);
}

/// <summary>A fake server, a session on it, and a provider caching into a temp folder.</summary>
internal sealed class S3Fixture : IDisposable
{
    public S3Fixture()
    {
        Provider = new S3RemoteFileProvider(Session, Path.Combine(Root, "s3cache"), Time);
        Server.Handle = Serve;
        SignIn("alice");
    }

    public string Root { get; } = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
    public FakeS3Server Server { get; } = new();
    public S3Session Session { get; } = new();
    public S3RemoteFileProvider Provider { get; }
    public FakeTime Time { get; } = new();

    /// <summary>"bucket/key" → content and id.</summary>
    public Dictionary<string, (string Text, Guid Id, Guid BaseId)> Objects { get; } = [];
    /// <summary>"bucket/key" → archived versions of it.</summary>
    public List<(string Path, string Text, Guid Id, Guid BaseId)> Archived { get; } = [];
    /// <summary>Keys whose hash the server has not computed, so they are not listed.</summary>
    public HashSet<string> Pending { get; } = [];
    /// <summary>Replaces every answer with this status.</summary>
    public int? Status { get; set; }
    /// <summary>Answers like objects put straight into Garage.</summary>
    public bool NoIds { get; set; }
    /// <summary>Entries listed as they are, whatever the objects hold.</summary>
    public List<S3Change> Listed { get; set; }
    /// <summary>How many downloads are still to arrive damaged.</summary>
    public int Corrupt { get; set; }

    public int Hits
    {
        get { lock (Server.Requests) return Server.Requests.Count; }
    }

    public List<string> Urls
    {
        get { lock (Server.Requests) return Server.Requests.Select(r => r.RawUrl).ToList(); }
    }

    public int Downloads => Urls.Count(u => !u.EndsWith("/changes"));

    public void SignIn(string user) =>
        Session.Set(Server.Url, "token-" + user, JsonSerializer.SerializeToElement(new { id = user, username = user }), Server.Id);

    public string Local(string bucketAndKey) => Path.Combine(Provider.CacheRoot!, bucketAndKey);

    public Guid Put(string bucketAndKey, string text)
    {
        var id = Guid.NewGuid();
        var baseId = Guid.NewGuid();
        if (Objects.TryGetValue(bucketAndKey, out var old))
        {
            baseId = old.BaseId;
            Archived.Add((bucketAndKey, old.Text, old.Id, old.BaseId));
        }
        Objects[bucketAndKey] = (text, id, baseId);
        return id;
    }

    /// <summary>Reads again, as once the change list has aged.</summary>
    public bool Refetch(string bucketAndKey)
    {
        Time.Advance(TimeSpan.FromSeconds(3));
        return Provider.TryEnsureLocal(Local(bucketAndKey));
    }

    private static string Hash(string text) => S3ChangeList.Hash(Encoding.UTF8.GetBytes(text));

    private IEnumerable<S3Change> Changes(string bucket)
    {
        S3Change Entry(string path, string text, Guid id, Guid baseId, int version, bool latest) =>
            new(path[(bucket.Length + 1)..], Hash(text), NoIds ? null! : id.ToString(), NoIds ? null! : baseId.ToString(), version, latest);
        var current = Objects.Where(o => o.Key.StartsWith(bucket + "/") && !Pending.Contains(o.Key))
            .Select(o => Entry(o.Key, o.Value.Text, o.Value.Id, o.Value.BaseId, 100, true));
        var archived = Archived.Where(o => o.Path.StartsWith(bucket + "/"))
            .Select((o, i) => Entry(o.Path, o.Text, o.Id, o.BaseId, i + 1, false));
        return current.Concat(archived);
    }

    private FakeResponse Serve(FakeRequest request)
    {
        if (Status is { } status)
            return new(status);

        var path = Uri.UnescapeDataString(request.RawUrl.Split('?')[0]);
        var parts = path["/api/buckets/".Length..].Split('/', 3);
        var bucket = parts[0];
        if (parts[1] == "changes")
        {
            var objects = Listed ?? [.. Changes(bucket)];
            var revision = S3ChangeList.Hash(JsonSerializer.SerializeToUtf8Bytes(objects));
            if (request.Headers["If-None-Match"]?.Trim('"') == revision)
                return new(304);
            return new(200, JsonSerializer.SerializeToUtf8Bytes(new { revision, objects }, JsonSerializerOptions.Web))
            { ContentType = "application/json" };
        }

        string key, text;
        if (parts[1] == "ids")
        {
            var id = Guid.Parse(parts[2].Split('/')[0]);
            var found = Archived.Select(a => (a.Path, a.Text, a.Id))
                .Concat(Objects.Select(o => (Path: o.Key, o.Value.Text, o.Value.Id)))
                .FirstOrDefault(o => o.Id == id);
            if (found.Path is null)
                return new(404);
            (key, text) = (found.Path[(bucket.Length + 1)..], found.Text);
        }
        else
        {
            if (!Objects.TryGetValue($"{bucket}/{parts[2]}", out var item))
                return new(404);
            (key, text) = (parts[2], item.Text);
        }

        var body = Encoding.UTF8.GetBytes(text);
        if (Corrupt > 0)
        {
            Corrupt--;
            body = [.. body, (byte)'?'];
        }
        var response = new FakeResponse(200, body);
        response.Headers["X-Calcpad-Key"] = Uri.EscapeDataString(key);
        if (!Pending.Contains($"{bucket}/{key}"))
            response.Headers["X-Calcpad-Sha256"] = Hash(text);
        return response;
    }

    public void Dispose()
    {
        FileReferences.RemoteProvider = null;
        Provider.Dispose();
        Server.Dispose();
        if (Directory.Exists(Root))
            Directory.Delete(Root, recursive: true);
    }
}
