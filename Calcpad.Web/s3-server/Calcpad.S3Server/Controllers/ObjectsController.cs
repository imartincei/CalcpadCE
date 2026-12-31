using System.Text.Json;
using Calcpad.Core;
using Calcpad.S3Server.Data;
using Calcpad.S3Server.Models;
using Calcpad.S3Server.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Net.Http.Headers;

namespace Calcpad.S3Server.Controllers
{
    /// <summary>Stops form model binding from consuming an upload sent with a form content type.</summary>
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class RawBodyAttribute : Attribute, IResourceFilter
    {
        public void OnResourceExecuting(ResourceExecutingContext context)
        {
            var factories = context.ValueProviderFactories;
            factories.RemoveType<FormValueProviderFactory>();
            factories.RemoveType<FormFileValueProviderFactory>();
            factories.RemoveType<JQueryFormValueProviderFactory>();
        }

        public void OnResourceExecuted(ResourceExecutedContext context) { }
    }

    [ApiController]
    [Route("api/buckets/{bucket}")]
    [Authorize]
    public partial class ObjectsController(S3ServerDbContext db, ObjectService objects, BucketAccess access) : ControllerBase
    {
        private const long MaxUploadBytes = 100 * 1024 * 1024;

        // Set by Authorize
        private bool _personal;

        private string TypeOf(string? type) => _personal ? "user" : type ?? "project";
        private ObjectInfo Typed(ObjectInfo info) => info with { Type = TypeOf(info.Type) };

        [HttpGet("objects")]
        public async Task<IActionResult> List(string bucket, [FromQuery] string? prefix, [FromQuery] bool versions = false) =>
            await Authorize(bucket, UserRole.Viewer)
            ?? Ok((await objects.ListAsync(bucket, prefix, versions, HttpContext.RequestAborted)).Select(Typed));

        /// <summary>Every version with its hash, under an ETag that changes with any of them.</summary>
        [HttpGet("changes")]
        public async Task<IActionResult> Changes(string bucket)
        {
            if (await Authorize(bucket, UserRole.Viewer) is { } refused)
                return refused;

            var changes = (await objects.ChangesAsync(bucket, HttpContext.RequestAborted))
                .Select(c => c with { Type = TypeOf(c.Type) }).ToList();
            var revision = S3ChangeList.Hash(JsonSerializer.SerializeToUtf8Bytes(changes, JsonSerializerOptions.Web))[..32];
            var etag = new EntityTagHeaderValue($"\"{revision}\"");
            Response.Headers.ETag = etag.ToString();
            Response.Headers.CacheControl = "private, no-cache";
            return Request.GetTypedHeaders().IfNoneMatch.Any(seen => seen.Compare(etag, useStrongComparison: false))
                ? StatusCode(StatusCodes.Status304NotModified)
                : Ok(new { revision, objects = changes });
        }

        [HttpGet("meta/{**key}")]
        public async Task<IActionResult> Meta(string bucket, string key) =>
            await Authorize(bucket, UserRole.Viewer)
            ?? await Guarded(async () => await objects.HeadAsync(bucket, key) is { } info ? Ok(Typed(info)) : NotFound());

        /// <summary>The latest version; <c>If-None-Match: {id}</c> returns 304 when it hasn't changed.</summary>
        [HttpGet("objects/{**key}")]
        public async Task<IActionResult> Get(string bucket, string key) =>
            await Authorize(bucket, UserRole.Viewer)
            ?? await Guarded(async () =>
            {
                var info = await objects.HeadAsync(bucket, key, HttpContext.RequestAborted);
                if (info is null)
                    return NotFound();
                if (Request.Headers.IfNoneMatch.ToString().Trim('"') is { Length: > 0 } seen
                    && string.Equals(seen, info.Id, StringComparison.OrdinalIgnoreCase) && !info.Altered)
                {
                    WriteHeaders(info);
                    return StatusCode(StatusCodes.Status304NotModified);
                }
                return await Content(bucket, info);
            });

        /// <summary>
        /// Stores a new version. <c>If-Match</c> names the id or SHA-256 of the version the upload is
        /// based on; without it the id in a worksheet's footer is used. <c>If-None-Match: *</c> only
        /// creates, <c>X-Calcpad-Keep-Lock: true</c> keeps the lock, and <c>X-Calcpad-Replace: true</c>
        /// needs no check-out.
        /// </summary>
        [HttpPut("objects/{**key}")]
        [RequestSizeLimit(MaxUploadBytes)]
        [RawBody]
        public async Task<IActionResult> Put(string bucket, string key) =>
            await Authorize(bucket, UserRole.Contributor)
            ?? await Guarded(async () =>
            {
                using var ms = new MemoryStream();
                await Request.Body.CopyToAsync(ms, HttpContext.RequestAborted);
                var expected = Request.Headers.IfMatch.ToString().Trim('"');
                var result = await objects.UploadAsync(bucket, key, ms.ToArray(),
                    expected.Length == 0 ? null : expected, CurrentCaller, HttpContext.RequestAborted,
                    createOnly: Request.Headers.IfNoneMatch.ToString() == "*",
                    keepLock: Request.Headers["X-Calcpad-Keep-Lock"] == "true",
                    replace: Request.Headers["X-Calcpad-Replace"] == "true");
                return Ok(Typed(result.Info));
            });

        [HttpDelete("objects/{**key}")]
        public async Task<IActionResult> Delete(string bucket, string key) =>
            await Authorize(bucket, UserRole.Contributor)
            ?? await Guarded(async () => await objects.DeleteAsync(bucket, key, CurrentCaller, HttpContext.RequestAborted,
                await access.CanAsync(User, bucket, UserRole.Admin)) ? NoContent() : NotFound());

        [HttpGet("locks")]
        public async Task<IActionResult> Locks(string bucket) =>
            await Authorize(bucket, UserRole.Viewer)
            ?? Ok((await objects.ListLocksAsync(bucket))
                .OrderBy(l => l.Key, StringComparer.Ordinal)
                .Select(l => LockDto.From(l, CurrentCaller.Id)));

        [HttpPut("locks/{**key}")]
        public async Task<IActionResult> Lock(string bucket, string key) =>
            await Authorize(bucket, UserRole.Contributor)
            ?? await Guarded(async () =>
                await objects.LockAsync(bucket, key, CurrentCaller, HttpContext.RequestAborted) is { } result
                    ? Ok(new { @lock = LockDto.From(result.Lock, CurrentCaller.Id), result.AlreadyHeld, info = Typed(result.Info) })
                    : NotFound(new { error = $"'{key}' not found" }));

        /// <summary>
        /// The owner or an admin. <c>?own=true</c> leaves another user's lock alone, and needs no access.
        /// </summary>
        [HttpDelete("locks/{**key}")]
        public async Task<IActionResult> Unlock(string bucket, string key, [FromQuery] bool own = false) =>
            await Authorize(bucket, own ? UserRole.None : UserRole.Viewer)
            ?? await Guarded(async () =>
            {
                var admin = await access.CanAsync(User, bucket, UserRole.Admin);
                await objects.ReleaseAsync(bucket, key, CurrentCaller, admin, own, HttpContext.RequestAborted);
                return NoContent();
            });

        private Caller CurrentCaller => new(
            User.FindFirst(AuthService.UserIdClaim)?.Value ?? string.Empty,
            User.FindFirst("username")?.Value ?? "unknown");

        /// <summary>The version an id or baseId names, searched under <paramref name="prefix"/>.</summary>
        [HttpGet("ids/{id:guid}")]
        public async Task<IActionResult> FindById(string bucket, Guid id, [FromQuery] string? prefix) =>
            await Authorize(bucket, UserRole.Viewer)
            ?? (await objects.FindByIdAsync(bucket, id, prefix, HttpContext.RequestAborted) is { } info ? Ok(Typed(info)) : NotFound());

        [HttpGet("ids/{id:guid}/content")]
        public async Task<IActionResult> ContentById(string bucket, Guid id, [FromQuery] string? prefix) =>
            await Authorize(bucket, UserRole.Viewer)
            ?? await Guarded(async () => await objects.FindByIdAsync(bucket, id, prefix, HttpContext.RequestAborted) is { } info
                ? await Content(bucket, info)
                : NotFound());

        [HttpGet("ids/{baseId:guid}/versions")]
        public async Task<IActionResult> Versions(string bucket, Guid baseId) =>
            await Authorize(bucket, UserRole.Viewer)
            ?? Ok((await objects.ListVersionsAsync(bucket, baseId, HttpContext.RequestAborted)).Select(Typed));

        private async Task<IActionResult> Content(string bucket, ObjectInfo info)
        {
            var content = await objects.OpenContentAsync(bucket, info, HttpContext.RequestAborted);
            if (content is null)
                return NotFound();
            WriteHeaders(info);
            Response.ContentLength = content.Length;
            return File(content.Content, "application/octet-stream");
        }

        private void WriteHeaders(ObjectInfo info)
        {
            Response.Headers.ETag = $"\"{info.Id}\"";
            Response.Headers["X-Calcpad-Key"] = Uri.EscapeDataString(info.Key);
            Response.Headers["X-Calcpad-Id"] = info.Id;
            Response.Headers["X-Calcpad-Base-Id"] = info.BaseId;
            Response.Headers["X-Calcpad-Version"] = info.Version.ToString();
            Response.Headers["X-Calcpad-Latest"] = info.Latest ? "true" : "false";
            Response.Headers["X-Calcpad-Sha256"] = info.Sha256;
        }

        private async Task<IActionResult?> Authorize(string bucket, UserRole required)
        {
            if (await db.Buckets.FindAsync(bucket) is not { } entry)
                return NotFound(new { error = $"Bucket '{bucket}' not found" });
            _personal = entry.Kind == BucketKind.User;
            return await access.CanAsync(User, bucket, required) ? null : Forbid();
        }

        private async Task<IActionResult> Guarded(Func<Task<IActionResult>> action)
        {
            try
            {
                return await action();
            }
            catch (UploadConflictException ex)
            {
                return Conflict(new
                {
                    error = ex.Message,
                    code = ex.Code,
                    current = ex.Current is { } c ? new { id = c.Id ?? c.Sha256, c.Version, c.UpdatedBy, c.UpdatedAt } : null
                });
            }
            catch (LockedException ex)
            {
                return StatusCode(StatusCodes.Status423Locked, new
                {
                    error = ex.Message,
                    lockedBy = ex.Held?.Username,
                    lockedAt = ex.Held?.LockedAt.ToString("O")
                });
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidDataException)
            {
                return BadRequest(new { error = ex.Message });
            }
        }
    }
}
