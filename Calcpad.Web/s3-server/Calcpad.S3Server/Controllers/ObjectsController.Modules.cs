using Calcpad.S3Server.Models;
using Calcpad.S3Server.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Calcpad.S3Server.Controllers
{
    public partial class ObjectsController
    {
        private const int MaxNoteLength = 4000;

        /// <summary>Submits a module version. <c>If-Match</c> works as for an upload.</summary>
        [HttpPut("modules/{**key}")]
        [RequestSizeLimit(MaxUploadBytes)]
        [RawBody]
        public async Task<IActionResult> Submit(string bucket, string key) =>
            await Authorize(bucket, UserRole.Contributor)
            ?? await Guarded(async () =>
            {
                if (_personal)
                    return BadRequest(new { error = "A personal bucket can't have modules. Submit it to a shared bucket." });
                using var ms = new MemoryStream();
                await Request.Body.CopyToAsync(ms, HttpContext.RequestAborted);
                var expected = Request.Headers.IfMatch.ToString().Trim('"');
                return Ok((await objects.SubmitAsync(bucket, key, ms.ToArray(), expected.Length == 0 ? null : expected,
                    CurrentCaller, HttpContext.RequestAborted)).Info);
            });

        [HttpGet("submissions")]
        public async Task<IActionResult> Submissions(string bucket)
        {
            if (await Authorize(bucket, UserRole.Viewer) is { } refused)
                return refused;
            var submissions = await objects.SubmissionsAsync(bucket, HttpContext.RequestAborted);
            var reviews = submissions.Count == 0 ? [] : await db.ModuleReviews.Where(m => m.BucketName == bucket).ToListAsync();
            return Ok(submissions.Select(s => new SubmissionDto(s.Info, s.Outdated,
                Stage(reviews, s.Info.Id, ReviewStage.Testing), Stage(reviews, s.Info.Id, ReviewStage.Vetting))));
        }

        /// <summary>Who tested and vetted a version, also after its approval.</summary>
        [HttpGet("ids/{id:guid}/reviews")]
        public async Task<IActionResult> VersionReviews(string bucket, Guid id)
        {
            if (await Authorize(bucket, UserRole.Viewer) is { } refused)
                return refused;
            var version = id.ToString();
            var reviews = await ReviewsOf(bucket, version);
            return Ok(new { testing = Stage(reviews, version, ReviewStage.Testing), vetting = Stage(reviews, version, ReviewStage.Vetting) });
        }

        /// <summary>Sets the caller's result for a stage. Vetting opens once testing is approved.</summary>
        [HttpPut("submissions/{id:guid}/{stage:regex(^(testing|vetting)$)}")]
        public async Task<IActionResult> Review(string bucket, Guid id, string stage, [FromBody] ReviewRequest request)
        {
            if (await Authorize(bucket, UserRole.Viewer) is { } refused)
                return refused;
            var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
            if (note?.Length > MaxNoteLength)
                return BadRequest(new { error = $"A note is limited to {MaxNoteLength} characters." });
            if (!request.Approved && note is null)
                return BadRequest(new { error = "Say in the note what has to change." });
            if (await Submission(bucket, id) is not { } info)
                return NotFound(new { error = "This version is not waiting for approval." });

            var caller = CurrentCaller;
            var reviewed = Enum.Parse<ReviewStage>(stage, ignoreCase: true);
            if (reviewed == ReviewStage.Vetting)
            {
                if (await db.Users.FindAsync(caller.Id) is not { IsQa: true })
                    return StatusCode(StatusCodes.Status403Forbidden, new { error = "Only users with QA rights can vet a module." });
                if (info.UpdatedBy == caller.Name)
                    return StatusCode(StatusCodes.Status403Forbidden, new { error = "Someone else has to vet a version you submitted." });
                if (Stage(await ReviewsOf(bucket, info.Id!), info.Id, ReviewStage.Testing).Status != StageDto.Approved)
                    return Conflict(new { error = "Testing has to be approved before the vetting starts.", code = "not_tested" });
            }

            var entry = await db.ModuleReviews.FindAsync(bucket, info.Id, reviewed, caller.Id);
            if (entry is null)
                db.ModuleReviews.Add(entry = new ModuleReview { BucketName = bucket, VersionId = info.Id!, Stage = reviewed, UserId = caller.Id });
            entry.Username = caller.Name;
            entry.ReviewedAt = DateTime.UtcNow;
            entry.Approved = request.Approved;
            entry.Note = note;
            await db.SaveChangesAsync();
            await RestartVettingAsync(bucket, info.Id!);
            return NoContent();
        }

        /// <summary>Takes back the caller's own result.</summary>
        [HttpDelete("submissions/{id:guid}/{stage:regex(^(testing|vetting)$)}")]
        public async Task<IActionResult> Unreview(string bucket, Guid id, string stage)
        {
            if (await Authorize(bucket, UserRole.Viewer) is { } refused)
                return refused;
            if (await Submission(bucket, id) is not { } info)
                return NotFound(new { error = "This version is not waiting for approval." });
            if (await db.ModuleReviews.FindAsync(bucket, info.Id, Enum.Parse<ReviewStage>(stage, ignoreCase: true), CurrentCaller.Id) is { } entry)
            {
                db.ModuleReviews.Remove(entry);
                await db.SaveChangesAsync();
                await RestartVettingAsync(bucket, info.Id!);
            }
            return NoContent();
        }

        /// <summary>A vetting approval counts only for the testing it was based on.</summary>
        private async Task RestartVettingAsync(string bucket, string version)
        {
            var reviews = await ReviewsOf(bucket, version);
            if (Stage(reviews, version, ReviewStage.Testing).Status == StageDto.Approved)
                return;
            db.ModuleReviews.RemoveRange(reviews.Where(r => r.Stage == ReviewStage.Vetting && r.Approved));
            await db.SaveChangesAsync();
        }

        private Task<List<ModuleReview>> ReviewsOf(string bucket, string version) =>
            db.ModuleReviews.Where(m => m.BucketName == bucket && m.VersionId == version).ToListAsync();

        [HttpPost("submissions/{id:guid}/approve")]
        public async Task<IActionResult> Approve(string bucket, Guid id) =>
            await Authorize(bucket, UserRole.Admin)
            ?? await Guarded(async () =>
            {
                var version = id.ToString();
                var reviews = await ReviewsOf(bucket, version);
                if (Enum.GetValues<ReviewStage>().Any(s => Stage(reviews, version, s).Status != StageDto.Approved))
                    return Conflict(new { error = "Testing and vetting both have to be approved first.", code = "not_vetted" });
                return await objects.ApproveAsync(bucket, id, CurrentCaller, HttpContext.RequestAborted) is { } info
                    ? Ok(info)
                    : NotFound(new { error = "This version is not waiting for approval." });
            });

        /// <summary>An admin, or whoever submitted it.</summary>
        [HttpPost("submissions/{id:guid}/reject")]
        public async Task<IActionResult> Reject(string bucket, Guid id)
        {
            if (await Authorize(bucket, UserRole.Contributor) is { } refused)
                return refused;
            if (await Submission(bucket, id) is not { } info)
                return NotFound(new { error = "This version is not waiting for approval." });
            if (info.UpdatedBy != CurrentCaller.Name && !await access.CanAsync(User, bucket, UserRole.Admin))
                return Forbid();
            return await objects.RejectAsync(bucket, id, HttpContext.RequestAborted)
                ? NoContent()
                : NotFound(new { error = "This version is not waiting for approval." });
        }

        private async Task<ObjectInfo?> Submission(string bucket, Guid id) =>
            await objects.FindSubmissionAsync(bucket, id, HttpContext.RequestAborted) is { State: ObjectService.SubmittedState } info
                ? info : null;

        private static StageDto Stage(IEnumerable<ModuleReview> reviews, string? id, ReviewStage stage)
        {
            var results = reviews.Where(r => r.VersionId == id && r.Stage == stage).OrderBy(r => r.ReviewedAt).ToList();
            var status = results.Count == 0 ? StageDto.Pending
                : results.TrueForAll(r => r.Approved) ? StageDto.Approved : StageDto.ChangesRequested;
            return new(status, [.. results.Select(r => new ReviewDto(r.Username, r.ReviewedAt.ToString("O"), r.Approved, r.Note))]);
        }
    }
}
