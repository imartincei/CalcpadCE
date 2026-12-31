using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Calcpad.Server.Services.S3
{
    /// <summary>The signed-in connection to a Calcpad S3 server; the token never leaves this process.</summary>
    public sealed class S3Session
    {
        private static readonly TimeSpan BackoffFor = TimeSpan.FromSeconds(30);

        /// <summary>One sign-in; anything remembered about the server is tied to it.</summary>
        public sealed class Connection(Uri baseUrl, string token, JsonElement user, Guid serverId)
        {
            private long _offlineUntil;

            public Uri BaseUrl => baseUrl;
            public JsonElement User => user;
            /// <summary>Set by the server, and the same at each of its addresses.</summary>
            public Guid ServerId => serverId;

            /// <summary>Names this sign-in's cache folder.</summary>
            public string Id { get; } = Guid.NewGuid().ToString("N")[..8];

            public bool IsBackingOff => Environment.TickCount64 < Interlocked.Read(ref _offlineUntil);
            public void BackOff() => Interlocked.Exchange(ref _offlineUntil, Environment.TickCount64 + (long)BackoffFor.TotalMilliseconds);
            public void Reached() => Interlocked.Exchange(ref _offlineUntil, 0);

            /// <summary>A request to <c>{BaseUrl}/api/{path}</c> carrying the session token.</summary>
            public HttpRequestMessage CreateRequest(HttpMethod method, string path)
            {
                var request = new HttpRequestMessage(method, new Uri(baseUrl, "api/" + path.TrimStart('/')));
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                return request;
            }
        }

        private volatile Connection? _current;
        private int _generation;

        /// <summary>Limit on the silence before a change list or a download starts.</summary>
        public static readonly TimeSpan AnswerWithin = TimeSpan.FromSeconds(5);
        /// <summary>Limit on a pause within a download.</summary>
        public static readonly TimeSpan PauseWithin = TimeSpan.FromSeconds(10);
        /// <summary>Limit on the silence before a check-out action gets an answer.</summary>
        public static readonly TimeSpan ActionAnswerWithin = TimeSpan.FromSeconds(15);
        /// <summary>Limit on silence for sign-ins, uploads, and relayed requests.</summary>
        public static readonly TimeSpan SlowAnswerWithin = TimeSpan.FromSeconds(60);

        // No overall timeout, so a transfer that is making progress is never cut off
        private static readonly HttpClient Http = new(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(5) })
        {
            Timeout = System.Threading.Timeout.InfiniteTimeSpan
        };

        /// <summary>Sends, giving up after <paramref name="silence"/> with nothing sent or received.</summary>
        public static async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, TimeSpan silence,
            HttpCompletionOption completion = HttpCompletionOption.ResponseContentRead, CancellationToken ct = default)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(silence);
            if (request.Content is { } body)
                request.Content = new ProgressContent(body, () =>
                {
                    // The server may answer before the whole body is sent
                    try { limit.CancelAfter(silence); }
                    catch (ObjectDisposedException) { }
                });
            return await Http.SendAsync(request, completion, limit.Token).ConfigureAwait(false);
        }

        /// <summary>The body of a response whose headers have arrived.</summary>
        public static async Task<byte[]> ReadBytesAsync(HttpResponseMessage response)
        {
            using var limit = new CancellationTokenSource(PauseWithin);
            await using var stream = await response.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false);
            using var bytes = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(buffer, limit.Token).ConfigureAwait(false)) > 0)
            {
                bytes.Write(buffer, 0, read);
                limit.CancelAfter(PauseWithin);
            }
            return bytes.ToArray();
        }

        /// <summary>Reads the body into memory, so that only a pause in it counts as silence.</summary>
        public static async Task BufferAsync(HttpResponseMessage response)
        {
            try
            {
                var buffered = new ByteArrayContent(await ReadBytesAsync(response).ConfigureAwait(false));
                foreach (var (name, values) in response.Content.Headers)
                    buffered.Headers.TryAddWithoutValidation(name, values);
                response.Content = buffered;
            }
            catch
            {
                response.Dispose();
                throw;
            }
        }

        /// <summary>Reports each chunk of a request body as it is sent.</summary>
        private sealed class ProgressContent : HttpContent
        {
            private readonly HttpContent _inner;
            private readonly Action _progress;
            private long? _start;
            private bool _sent;

            public ProgressContent(HttpContent inner, Action progress)
            {
                (_inner, _progress) = (inner, progress);
                foreach (var (name, values) in inner.Headers)
                    Headers.TryAddWithoutValidation(name, values);
            }

            protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
                SerializeToStreamAsync(stream, context, default);

            protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken ct)
            {
                var source = await _inner.ReadAsStreamAsync(ct).ConfigureAwait(false);
                // A redirect sends the body again
                if (source.CanSeek)
                    source.Position = _start ??= source.Position;
                else if (_sent)
                    throw new InvalidOperationException("The request body cannot be sent again.");
                _sent = true;
                var buffer = new byte[81920];
                int read;
                while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    await stream.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    _progress();
                }
            }

            protected override bool TryComputeLength(out long length)
            {
                length = _inner.Headers.ContentLength ?? -1;
                return length >= 0;
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                    _inner.Dispose();
                base.Dispose(disposing);
            }
        }

        /// <summary>Raised after a sign-in stops being current.</summary>
        public event Action<Connection>? Ended;

        public Connection? Current => _current;
        /// <summary>Changes on every sign-in and sign-out.</summary>
        public int Generation => Volatile.Read(ref _generation);
        public bool IsConnected => _current is not null;
        public Uri? BaseUrl => _current?.BaseUrl;
        public JsonElement? User => _current?.User;

        public void Set(Uri baseUrl, string token, JsonElement user, Guid serverId)
        {
            var previous = Interlocked.Exchange(ref _current, new Connection(baseUrl, token, user.Clone(), serverId));
            Interlocked.Increment(ref _generation);
            if (previous is not null)
                Ended?.Invoke(previous);
        }

        public void Clear()
        {
            if (Interlocked.Exchange(ref _current, null) is not { } previous)
                return;
            Interlocked.Increment(ref _generation);
            Ended?.Invoke(previous);
        }

        /// <summary>Signs out only if <paramref name="connection"/> is still the current one.</summary>
        public bool Expire(Connection connection)
        {
            if (Interlocked.CompareExchange(ref _current, null, connection) != connection)
                return false;
            Interlocked.Increment(ref _generation);
            Ended?.Invoke(connection);
            return true;
        }

        public static string EscapeKey(string key) =>
            string.Join('/', key.Split('/').Select(Uri.EscapeDataString));

        /// <summary>False for segments a URL would collapse, which could leave the intended route.</summary>
        public static bool HasNoDotSegments(string path) =>
            !path.Split('/', '\\').Any(s => s is "." or "..");

        public static Uri NormalizeBaseUrl(string url)
        {
            var uri = new Uri(url.Trim(), UriKind.Absolute);
            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
                throw new ArgumentException("The S3 server URL must be http or https.");
            return new Uri(uri.GetLeftPart(UriPartial.Path).TrimEnd('/') + "/");
        }
    }
}
