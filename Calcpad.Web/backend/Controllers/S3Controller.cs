using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Calcpad.Core;
using Calcpad.Server.Services.S3;
using Microsoft.AspNetCore.Mvc;

namespace Calcpad.Server.Controllers
{
    /// <summary>
    /// The frontend's way to the S3 server: sign-in, uploads, and a pass-through for everything
    /// else, so the session token stays in this process.
    /// </summary>
    [ApiController]
    [Route("api/s3")]
    public partial class S3Controller(S3Session session, S3RemoteFileProvider provider) : ControllerBase
    {
        private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
        // The S3 server's limit; JSON escaping can double an upload body
        private const long MaxObjectBytes = 100 * 1024 * 1024;
        private const long MaxUploadBodyBytes = 2 * MaxObjectBytes + 1024 * 1024;
        private static readonly HashSet<string> ImageExtensions =
            new([".png", ".jpg", ".jpeg", ".gif", ".webp", ".svg"], StringComparer.OrdinalIgnoreCase);

        private sealed record RemoteObject(string Key, bool Latest, string? Id, string? BaseId, int Version,
            string? UpdatedBy, string? UpdatedAt, string? Sha256 = null, string? UploadSha256 = null);

        public sealed record SessionRequest(string Url, string Username, string Password);
        /// <param name="Replace">The id of the version to replace, which the server archives.</param>
        /// <param name="Module">Submits the content as a module version for approval.</param>
        public sealed record UploadRequest(string Bucket, string Key, string Content, string? SourceFilePath,
            string? Replace = null, bool Module = false);
        public sealed record ImageRequest(string SourceFilePath, string Path, byte[] Data, string? Replace = null);

        [HttpGet("session")]
        public IActionResult GetSession() => Ok(SessionInfo());

        [HttpPost("session")]
        public async Task<IActionResult> StartSession([FromBody] SessionRequest request)
        {
            Uri baseUrl;
            try
            {
                baseUrl = S3Session.NormalizeBaseUrl(request.Url);
            }
            catch (Exception ex) when (ex is UriFormatException or ArgumentException)
            {
                return BadRequest(new { error = ex.Message });
            }

            try
            {
                using var login = new HttpRequestMessage(HttpMethod.Post, new Uri(baseUrl, "api/auth/login"))
                {
                    Content = JsonContent.Create(new { request.Username, request.Password })
                };
                using var response = await S3Session.SendAsync(login, S3Session.SlowAnswerWithin, ct: HttpContext.RequestAborted);
                if (!response.IsSuccessStatusCode)
                    return await RelayError(response);

                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(HttpContext.RequestAborted));
                var token = json.RootElement.GetProperty("token").GetString();
                if (string.IsNullOrEmpty(token))
                    return StatusCode(StatusCodes.Status502BadGateway, new { error = "The S3 server returned no token." });

                if (!json.RootElement.TryGetProperty("serverId", out var id) || !id.TryGetGuid(out var serverId))
                    return BadGateway("The S3 server returned no server ID. Update the S3 server.");

                session.Set(baseUrl, token, json.RootElement.GetProperty("user"), serverId);
                return Ok(SessionInfo());
            }
            catch (Exception ex) when (IsUnreachable(ex))
            {
                return BadGateway($"Could not reach {baseUrl}: {ex.Message}");
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
            {
                return BadGateway($"{baseUrl} did not answer like a CalcpadCE S3 server.");
            }
        }

        [HttpDelete("session")]
        public IActionResult EndSession()
        {
            session.Clear();
            return Ok(SessionInfo());
        }

        /// <summary>
        /// Uploads worksheet text and returns its info, so the editor can stamp the new baseId/id/version.
        /// An existing file is refused, unless the request names the version it replaces.
        /// </summary>
        [HttpPost("upload")]
        [RequestSizeLimit(MaxUploadBodyBytes)]
        public async Task<IActionResult> Upload([FromBody] UploadRequest request)
        {
            if (session.Current is not { } connection)
                return NotSignedIn();

            var key = request.Key.Replace('\\', '/').Trim('/');
            if (!PathRoots.IsValidBucketName(request.Bucket) || key.Length == 0 || !S3Session.HasNoDotSegments(key))
                return BadRequest(new { error = "Invalid bucket or key." });

            byte[]? original = null;
            if (FileMetadata.IsCompiled(key) && request.SourceFilePath is { } source
                && FileMetadata.IsCompiled(source) && System.IO.File.Exists(source))
                original = await System.IO.File.ReadAllBytesAsync(source, HttpContext.RequestAborted);
            var body = FileMetadata.EncodeText(request.Content, key, original);
            if (body.LongLength > MaxObjectBytes)
                return TooLarge();

            return await Put(connection, request.Bucket, key, body, info => new { info }, request.Replace, request.Module);
        }

        /// <summary>
        /// Uploads an image pasted into a checked-out worksheet as a new file. The path is relative to
        /// the worksheet's folder, or to the bucket when it starts with "/".
        /// </summary>
        [HttpPost("image")]
        [RequestSizeLimit(MaxUploadBodyBytes)]
        public async Task<IActionResult> UploadImage([FromBody] ImageRequest request)
        {
            if (session.Current is not { } connection)
                return NotSignedIn();
            if (Copies.Find(connection, null, request.SourceFilePath) is not var (copy, bucket, worksheet)
                || Copies.Locate(connection, bucket, worksheet)?.Path != copy.Path
                || Copies.Read(copy.RecordPath) is not { Output: false })
                return BadRequest(new { error = "The worksheet is not checked out here." });
            if (ImageKey(worksheet, request.Path) is not { } key)
                return BadRequest(new { error = "Enter a path in the bucket, ending in .png, .jpg, .jpeg, .gif, .webp, or .svg." });
            if (request.Data.LongLength > MaxObjectBytes)
                return TooLarge();

            var src = Path.GetRelativePath("/" + Path.GetDirectoryName(worksheet), "/" + key).Replace('\\', '/');
            return await Put(connection, bucket, key, request.Data,
                _ => new { key, src = src.StartsWith("../", StringComparison.Ordinal) ? src : "./" + src }, request.Replace);
        }

        /// <summary>Null when the path leaves the bucket or can't be written as an image source.</summary>
        private static string? ImageKey(string worksheet, string path)
        {
            path = path.Trim().Replace('\\', '/').Normalize();
            var parts = path.StartsWith('/') ? [] : worksheet.Split('/')[..^1].ToList();
            foreach (var part in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                if (part == "..")
                {
                    if (parts.Count == 0)
                        return null;
                    parts.RemoveAt(parts.Count - 1);
                }
                else if (part != ".")
                    parts.Add(part);
            }
            var key = string.Join('/', parts);
            // A quote would end the comment, and %name% is an environment variable
            return key.AsSpan().ContainsAny("'\"%{}") || !ImageExtensions.Contains(Path.GetExtension(key)) ? null : key;
        }

        private async Task<IActionResult> Put(S3Session.Connection connection, string bucket, string key, byte[] body,
            Func<RemoteObject, object> answer, string? replace, bool module = false)
        {
            using var upload = connection.CreateRequest(HttpMethod.Put,
                $"buckets/{Uri.EscapeDataString(bucket)}/{(module ? "modules" : "objects")}/{S3Session.EscapeKey(key)}");
            upload.Content = new ByteArrayContent(body);
            if (replace is not null)
                upload.Headers.TryAddWithoutValidation("If-Match", $"\"{replace}\"");
            if (!module)
                upload.Headers.TryAddWithoutValidation(replace is null ? "If-None-Match" : "X-Calcpad-Replace", replace is null ? "*" : "true");

            try
            {
                using var response = await S3Session.SendAsync(upload, S3Session.SlowAnswerWithin, ct: HttpContext.RequestAborted);
                if (response.StatusCode == HttpStatusCode.Unauthorized)
                    session.Expire(connection);
                if (!response.IsSuccessStatusCode)
                    return await RelayError(response);

                connection.Reached();
                var info = await response.Content.ReadFromJsonAsync<RemoteObject>(JsonOptions, HttpContext.RequestAborted);
                if (info?.Id is null || info.BaseId is null)
                    return BadGateway("The S3 server returned no version info.");

                provider.Invalidate(bucket);
                return Ok(answer(info));
            }
            catch (Exception ex) when (IsUnreachable(ex) || ex is JsonException)
            {
                return BadGateway(ex.Message);
            }
        }

        /// <summary>Forwards <c>/api/s3/remote/{path}</c> to <c>{server}/api/{path}</c> with the session token.</summary>
        [AcceptVerbs("GET", "POST", "PUT", "DELETE")]
        [Route("remote/{**path}")]
        [RequestSizeLimit(MaxObjectBytes)]
        public async Task<IActionResult> Remote(string path)
        {
            if (session.Current is not { } connection)
                return NotSignedIn();
            if (!S3Session.HasNoDotSegments(path ?? string.Empty))
                return BadRequest(new { error = "Invalid path." });
            if (Request.ContentLength > MaxObjectBytes)
                return TooLarge();

            using var forward = connection.CreateRequest(new HttpMethod(Request.Method),
                S3Session.EscapeKey(path ?? string.Empty) + Request.QueryString);
            if (Request.ContentLength > 0 || Request.Headers.TransferEncoding.Count > 0)
            {
                forward.Content = new StreamContent(Request.Body);
                forward.Content.Headers.ContentLength = Request.ContentLength;
                forward.Content.Headers.TryAddWithoutValidation("Content-Type", Request.ContentType ?? "application/json");
            }
            foreach (var name in (string[])["If-Match", "If-None-Match"])
                if (Request.Headers.TryGetValue(name, out var value))
                    forward.Headers.TryAddWithoutValidation(name, (IEnumerable<string?>)value);

            HttpResponseMessage response;
            try
            {
                response = await S3Session.SendAsync(forward, S3Session.SlowAnswerWithin,
                    HttpCompletionOption.ResponseHeadersRead, HttpContext.RequestAborted);
            }
            catch (Exception ex) when (IsUnreachable(ex))
            {
                return BadGateway(ex.Message);
            }

            using (response)
            {
                if ((int)response.StatusCode < 500)
                    connection.Reached();
                if (response.StatusCode == HttpStatusCode.Unauthorized)
                    session.Expire(connection);
                if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound
                    && HttpMethods.IsGet(Request.Method)
                    && path?.Split('/') is ["buckets", var bucket, "changes"])
                    provider.Deny(connection, bucket);
                await Stream(response);
                return new EmptyResult();
            }
        }

        private async Task Stream(HttpResponseMessage response)
        {
            Response.StatusCode = (int)response.StatusCode;
            if (response.Content.Headers.ContentType is { } type)
                Response.ContentType = type.ToString();
            if (response.Headers.ETag is { } etag)
                Response.Headers.ETag = etag.ToString();
            foreach (var (name, values) in response.Headers)
                if (name.StartsWith("X-Calcpad-", StringComparison.OrdinalIgnoreCase))
                    Response.Headers[name] = values.ToArray();

            if (response.StatusCode is HttpStatusCode.NoContent or HttpStatusCode.NotModified)
                return;
            Response.ContentLength = response.Content.Headers.ContentLength;
            await response.Content.CopyToAsync(Response.Body, HttpContext.RequestAborted);
        }

        /// <summary>A transport failure or timeout, as opposed to the caller giving up.</summary>
        private bool IsUnreachable(Exception ex) =>
            ex is HttpRequestException or IOException
            || ex is OperationCanceledException && !HttpContext.RequestAborted.IsCancellationRequested;

        private object SessionInfo() => new
        {
            connected = session.IsConnected,
            url = session.BaseUrl?.ToString(),
            user = session.User
        };

        private ObjectResult NotSignedIn() =>
            StatusCode(StatusCodes.Status401Unauthorized, new { error = "Not signed in to an S3 server." });

        private ObjectResult BadGateway(string error) =>
            StatusCode(StatusCodes.Status502BadGateway, new { error });

        private ObjectResult TooLarge() =>
            StatusCode(StatusCodes.Status413PayloadTooLarge, new { error = "Files are limited to 100 MB." });

        private static async Task<IActionResult> RelayError(HttpResponseMessage response)
        {
            var body = await response.Content.ReadAsStringAsync();
            return new ContentResult
            {
                StatusCode = (int)response.StatusCode,
                Content = body,
                ContentType = response.Content.Headers.ContentType?.ToString() ?? "application/json"
            };
        }
    }
}
