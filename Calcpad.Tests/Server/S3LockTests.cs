using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Calcpad.Core;
using Calcpad.S3Server.Data;
using Calcpad.S3Server.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Calcpad.Tests.S3LockApp;

namespace Calcpad.Tests;

/// <summary>Check-out locks on the S3 server.</summary>
public sealed class S3LockTests : IAsyncLifetime
{
    private S3LockApp _s3;
    private HttpClient _alice, _bob;
    private string _aliceId;

    public async Task InitializeAsync()
    {
        _s3 = await StartAsync();
        (_alice, _aliceId) = await _s3.AddUserAsync("alice");
        (_bob, _) = await _s3.AddUserAsync("bob");
        await ExpectAsync(HttpStatusCode.OK, Put(_alice, "a.cpd", "a = 1\n"));
    }

    public async Task DisposeAsync() => await _s3.DisposeAsync();

    private static Task<HttpResponseMessage> Put(HttpClient client, string key, string text, string ifMatch = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, $"api/buckets/lib/objects/{key}")
        {
            Content = new ByteArrayContent(Encoding.UTF8.GetBytes(text))
        };
        if (ifMatch is not null)
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        return client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> Lock(HttpClient client, string key = "a.cpd") =>
        client.PutAsync($"api/buckets/lib/locks/{key}", null);

    private static Task<HttpResponseMessage> Unlock(HttpClient client, string query = "") =>
        client.DeleteAsync("api/buckets/lib/locks/a.cpd" + query);

    private static async Task<JsonElement> Json(Task<HttpResponseMessage> request, HttpStatusCode expected = HttpStatusCode.OK) =>
        JsonDocument.Parse(await ExpectAsync(expected, request)).RootElement;

    private async Task<string> CurrentId() =>
        (await Json(_alice.GetAsync("api/buckets/lib/meta/a.cpd"))).GetProperty("id").GetString();

    private async Task<int> LockCount() => (await Json(_alice.GetAsync("api/buckets/lib/locks"))).GetArrayLength();

    [Fact]
    public async Task OneLock_ForTwoUsers()
    {
        var taken = await Json(Lock(_alice));
        Assert.Equal("alice", taken.GetProperty("lock").GetProperty("lockedBy").GetString());
        Assert.False(taken.GetProperty("alreadyHeld").GetBoolean());
        Assert.Equal(await CurrentId(), taken.GetProperty("info").GetProperty("id").GetString());
        Assert.True((await Json(Lock(_alice))).GetProperty("alreadyHeld").GetBoolean());

        var refused = await Json(Lock(_bob), HttpStatusCode.Locked);
        Assert.Equal("alice", refused.GetProperty("lockedBy").GetString());
        Assert.EndsWith("Z", refused.GetProperty("lockedAt").GetString());
        await ExpectAsync(HttpStatusCode.NotFound, Lock(_bob, "missing.cpd"));
        await ExpectAsync(HttpStatusCode.NotFound, Lock(_bob, "A.cpd"));

        var (viewer, _) = await _s3.AddUserAsync("vera", UserRole.Viewer);
        await ExpectAsync(HttpStatusCode.Forbidden, Lock(viewer));
    }

    [Fact]
    public async Task OnlyTheOwnerOrAnAdmin_Releases()
    {
        await ExpectAsync(HttpStatusCode.OK, Lock(_alice));
        await ExpectAsync(HttpStatusCode.Locked, Unlock(_bob));
        await ExpectAsync(HttpStatusCode.NoContent, Unlock(_bob, "?own=true"));
        await ExpectAsync(HttpStatusCode.NoContent, Unlock(_s3.Admin, "?own=true"));
        Assert.Equal(1, await LockCount());

        await ExpectAsync(HttpStatusCode.NoContent, Unlock(_alice));
        Assert.Equal(0, await LockCount());
        await ExpectAsync(HttpStatusCode.NoContent, Unlock(_alice));

        await ExpectAsync(HttpStatusCode.OK, Lock(_alice));
        await ExpectAsync(HttpStatusCode.NoContent, Unlock(_s3.Admin));
        Assert.Equal(0, await LockCount());
    }

    [Fact]
    public async Task Upload_NeedsTheLockAndTheLatestBase_AndReleasesIt()
    {
        var first = await CurrentId();
        await ExpectAsync(HttpStatusCode.Locked, Put(_alice, "a.cpd", "a = 2\n", first));
        await ExpectAsync(HttpStatusCode.OK, Lock(_alice));
        await ExpectAsync(HttpStatusCode.Locked, Put(_bob, "a.cpd", "a = 2\n", first));
        await ExpectAsync(HttpStatusCode.Conflict, Put(_alice, "a.cpd", "a = 2\n", "*"));
        await ExpectAsync(HttpStatusCode.Conflict, Put(_alice, "a.cpd", "a = 2\n", "stale"));
        await ExpectAsync(HttpStatusCode.Conflict, Put(_alice, "a.cpd", "a = 2\n"));
        Assert.Equal(1, await LockCount());

        var stored = await Json(Put(_alice, "a.cpd", "a = 2\n", first));
        Assert.Equal(2, stored.GetProperty("version").GetInt32());
        Assert.Equal(0, await LockCount());

        // A retry after a lost reply neither conflicts nor adds a version
        var again = await Json(Put(_alice, "a.cpd", "a = 2\n", first));
        Assert.Equal(stored.GetProperty("id").GetString(), again.GetProperty("id").GetString());
    }

    [Fact]
    public async Task Upload_OfADataFile_NeedsTheBaseToo()
    {
        await ExpectAsync(HttpStatusCode.OK, Put(_alice, "d.csv", "1,2\n"));
        await ExpectAsync(HttpStatusCode.OK, Lock(_alice, "d.csv"));
        await ExpectAsync(HttpStatusCode.Conflict, Put(_alice, "d.csv", "3,4\n"));
        await ExpectAsync(HttpStatusCode.OK, Put(_alice, "d.csv", "3,4\n", S3ChangeList.Hash("1,2\n"u8)));
    }

    [Fact]
    public async Task AnObjectPutStraightIntoGarage_IsBasedOnItsHash()
    {
        _s3.Store.PutDirect("g.cpd", "g = 1\n");
        var taken = await Json(Lock(_alice, "g.cpd"));
        var hash = taken.GetProperty("info").GetProperty("sha256").GetString();
        Assert.Equal(S3ChangeList.Hash("g = 1\n"u8), hash);

        await ExpectAsync(HttpStatusCode.Conflict, Put(_alice, "g.cpd", "g = 2\n"));
        await ExpectAsync(HttpStatusCode.OK, Put(_alice, "g.cpd", "g = 2\n", hash));
    }

    [Fact]
    public async Task ConcurrentCheckouts_GiveOneLock()
    {
        var replies = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => Lock(i % 2 == 0 ? _alice : _bob)));

        Assert.Equal(10, replies.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(10, replies.Count(r => r.StatusCode == HttpStatusCode.Locked));
        Assert.Equal(1, await LockCount());
    }

    [Fact]
    public async Task Changes_ShowLocks_AndTheRevisionFollows()
    {
        async Task<(string Revision, string LockedBy)> Changes()
        {
            var json = await Json(_bob.GetAsync("api/buckets/lib/changes"));
            return (json.GetProperty("revision").GetString(),
                json.GetProperty("objects")[0].GetProperty("lockedBy").GetString());
        }

        var free = await Changes();
        Assert.Null(free.LockedBy);
        await ExpectAsync(HttpStatusCode.OK, Lock(_alice));
        var held = await Changes();
        Assert.Equal("alice", held.LockedBy);
        Assert.NotEqual(free.Revision, held.Revision);
        await ExpectAsync(HttpStatusCode.NoContent, Unlock(_alice));
        Assert.Equal(free, await Changes());
    }

    [Fact]
    public async Task Delete_IsRefusedUnderAnotherUsersLock_AndDropsOnesOwn()
    {
        await ExpectAsync(HttpStatusCode.OK, Lock(_alice));
        await ExpectAsync(HttpStatusCode.Locked, _bob.DeleteAsync("api/buckets/lib/objects/a.cpd"));
        await ExpectAsync(HttpStatusCode.Locked, _s3.Admin.DeleteAsync("api/buckets/lib/objects/a.cpd"));
        await ExpectAsync(HttpStatusCode.NoContent, _alice.DeleteAsync("api/buckets/lib/objects/a.cpd"));
        Assert.Equal(0, await LockCount());
        await ExpectAsync(HttpStatusCode.Conflict, Put(_alice, "a.cpd", "a = 2\n", "any-base"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADeactivatedOrDeletedUser_LosesTheirLocks(bool delete)
    {
        await ExpectAsync(HttpStatusCode.OK, Lock(_alice));

        await ExpectAsync(delete ? HttpStatusCode.NoContent : HttpStatusCode.OK, delete
            ? _s3.Admin.DeleteAsync($"api/users/{_aliceId}")
            : _s3.Admin.PutAsJsonAsync($"api/users/{_aliceId}", new { isActive = false }));

        await ExpectAsync(HttpStatusCode.OK, Lock(_bob));
    }

    [Fact]
    public async Task DeletingABucket_DropsItsLocks()
    {
        await ExpectAsync(HttpStatusCode.OK, Lock(_alice));
        _s3.Store.Objects.Clear();
        await ExpectAsync(HttpStatusCode.NoContent, _s3.Admin.DeleteAsync("api/buckets/lib"));
        await ExpectAsync(HttpStatusCode.Created, _s3.Admin.PostAsJsonAsync("api/buckets", new { name = "lib" }));
        Assert.Equal(0, await LockCount());
    }

    [Fact]
    public async Task ADatabaseFromBeforeLocks_GetsTheTable()
    {
        using (var scope = _s3.App.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<S3ServerDbContext>().Database.ExecuteSqlRawAsync("DROP TABLE \"Locks\"");

        await _s3.RestartAsync();
        _alice = await _s3.LoginAsync("alice");

        await ExpectAsync(HttpStatusCode.OK, Lock(_alice));
        Assert.Equal(1, await LockCount());
    }
}
