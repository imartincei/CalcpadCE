using System.Text;
using Calcpad.Core;
using Calcpad.S3Server.Services;

namespace Calcpad.Tests;

/// <summary>Objects put straight into Garage: hashing and index refresh.</summary>
public class S3ServerHashTests
{
    private const string Bucket = "lib";

    private static readonly Caller Alice = new("1", "alice");

    private readonly FakeS3Store _store = new();
    private readonly FakeTime _time = new();
    private readonly ObjectService _service;

    public S3ServerHashTests() => _service = new ObjectService(_store, new FakeLockStore(), new FakeModuleStore(), time: _time);

    private static string Hash(string text) => S3ChangeList.Hash(Encoding.UTF8.GetBytes(text));

    private async Task<IReadOnlyList<S3Change>> Refresh()
    {
        _time.Advance(TimeSpan.FromSeconds(31));
        await _service.ChangesAsync(Bucket);
        await _service.PendingHashes;
        return await _service.ChangesAsync(Bucket);
    }

    [Fact]
    public async Task DirectObject_IsHashedOnce_KeepingContentAndMetadata()
    {
        _store.PutDirect("a.cpd", "a = 1\n", ("title", "Mine"));

        var listed = Assert.Single(await Refresh());

        Assert.Equal(("a.cpd", Hash("a = 1\n"), null, null, 0, true),
            (listed.Key, listed.Sha256, listed.Id, listed.BaseId, listed.Version, listed.Latest));
        var stored = _store.Objects["a.cpd"];
        Assert.Equal("a = 1\n", Encoding.UTF8.GetString(stored.Body));
        Assert.Equal("text/x-direct", stored.ContentType);
        Assert.Equal(["sha256", "sha256-etag", "title", "upload-sha256"], stored.Meta.Keys.Order());

        await Refresh();
        await Refresh();
        Assert.Equal(1, _store.Reads["a.cpd"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReplacedDirectly_KeepingTheOldHash_IsHashedAgain(bool keepsETag)
    {
        await _service.UploadAsync(Bucket, "a.cpd", "a = 1\n"u8.ToArray(), null, Alice);
        var meta = _store.Objects["a.cpd"].Meta.Where(m => keepsETag || m.Key != "sha256-etag")
            .Select(m => (m.Key, m.Value)).ToArray();
        _store.PutDirect("a.cpd", "a = 2\n", meta);

        Assert.Null((await _service.HeadAsync(Bucket, "a.cpd"))!.Sha256);
        Assert.Equal(Hash("a = 2\n"), (await Refresh()).Single(c => c.Latest).Sha256);

        await Refresh();
        await Refresh();
        Assert.Equal(1, _store.Reads["a.cpd"]);
    }

    [Fact]
    public async Task Upload_IsNotHashedAgain()
    {
        var uploaded = await _service.UploadAsync(Bucket, "a.cpd", "a = 1\n"u8.ToArray(), null, Alice);

        Assert.Equal(uploaded.Info.Sha256, Assert.Single(await Refresh()).Sha256);
        Assert.Empty(_store.Reads);
    }

    [Fact]
    public async Task Listing_DoesNotWaitForTheHash()
    {
        var release = new TaskCompletionSource();
        _store.BeforeRead = _ => release.Task;
        _store.PutDirect("a.cpd", "a = 1\n");

        Assert.Single(await _service.ListAsync(Bucket, null, includeVersions: false));
        Assert.Empty(await _service.ChangesAsync(Bucket));

        release.SetResult();
        await _service.PendingHashes;
        Assert.Single(await _service.ChangesAsync(Bucket));
    }

    [Fact]
    public async Task UploadDuringHashing_IsNotOverwritten()
    {
        var reading = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        _store.BeforeRead = _ =>
        {
            reading.TrySetResult();
            return release.Task;
        };
        _store.PutDirect("a.cpd", "a = 1\n");
        await _service.ChangesAsync(Bucket);
        await reading.Task;

        _store.BeforeRead = null;
        await _service.LockAsync(Bucket, "a.cpd", Alice);
        var uploaded = await _service.UploadAsync(Bucket, "a.cpd", "a = 2\n"u8.ToArray(), Hash("a = 1\n"), Alice);
        release.SetResult();
        await _service.PendingHashes;

        Assert.Equal(uploaded.Content, _store.Objects["a.cpd"].Body);
        var latest = Assert.Single(await _service.ChangesAsync(Bucket), c => c.Latest);
        Assert.Equal((uploaded.Info.Id, uploaded.Info.Sha256), (latest.Id, latest.Sha256));
    }

    [Fact]
    public async Task FailedHash_IsTriedAgainAtTheNextRefresh()
    {
        _store.BeforeRead = _ => Task.FromException(new IOException("down"));
        _store.PutDirect("a.cpd", "a = 1\n");
        Assert.Empty(await Refresh());

        _store.BeforeRead = null;
        Assert.Single(await Refresh());
    }

    [Fact]
    public async Task Refresh_FindsAddedReplacedAndRemovedObjects_AtMostEvery30Seconds()
    {
        _store.PutDirect("a.cpd", "a = 1\n");
        _store.PutDirect("b.cpd", "b = 1\n");
        Assert.Equal(2, (await Refresh()).Count);

        _store.PutDirect("a.cpd", "a = 2\n");
        _store.PutDirect("c.cpd", "c = 1\n");
        _store.Objects.TryRemove("b.cpd", out _);
        _time.Advance(TimeSpan.FromSeconds(10));
        var lists = _store.Lists;
        Assert.Equal(["a.cpd", "b.cpd"], (await _service.ChangesAsync(Bucket)).Select(c => c.Key));
        Assert.Equal(lists, _store.Lists);

        var changes = await Refresh();

        Assert.Equal(["a.cpd", "c.cpd"], changes.Select(c => c.Key));
        Assert.Equal(Hash("a = 2\n"), changes[0].Sha256);

        // Nothing changed, so nothing is looked at again
        await Refresh();
        var heads = _store.Heads;
        await Refresh();
        Assert.Equal(heads, _store.Heads);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Refresh_DoesNotUndoAChangeMadeMeanwhile(bool delete)
    {
        var first = await _service.UploadAsync(Bucket, "a.cpd", "a = 1\n"u8.ToArray(), null, Alice);
        await _service.ChangesAsync(Bucket);
        if (!delete)
            await _service.LockAsync(Bucket, "a.cpd", Alice);
        var listing = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        _store.BeforeList = () =>
        {
            listing.TrySetResult();
            return release.Task;
        };
        _time.Advance(TimeSpan.FromSeconds(31));
        var refresh = _service.ChangesAsync(Bucket);
        await listing.Task;

        string id = null;
        if (delete)
            await _service.DeleteAsync(Bucket, "a.cpd", Alice);
        else
            id = (await _service.UploadAsync(Bucket, "a.cpd",
                Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(first.Content).Replace("a = 1", "a = 2")), null, Alice)).Info.Id;
        release.SetResult();
        var changes = await refresh;

        Assert.Equal(id, changes.SingleOrDefault(c => c.Latest)?.Id);
        Assert.Single(changes, c => !c.Latest);
    }

    [Fact]
    public async Task DirectChangeSeenByAGet_RefreshesTheNextListing()
    {
        _store.PutDirect("a.cpd", "a = 1\n");
        await Refresh();

        _store.PutDirect("a.cpd", "a = 2\n");
        Assert.Null((await _service.HeadAsync(Bucket, "a.cpd"))!.Sha256);
        await _service.ChangesAsync(Bucket);
        await _service.PendingHashes;

        Assert.Equal(Hash("a = 2\n"), Assert.Single(await _service.ChangesAsync(Bucket)).Sha256);
    }

    [Fact]
    public void IdRules()
    {
        Guid shared = Guid.NewGuid(), old = Guid.NewGuid(), renamed = Guid.NewGuid();
        S3Change At(string key, Guid id, int version, bool latest) =>
            new(key, "0", id.ToString().ToUpperInvariant(), shared.ToString(), version, latest);
        var list = new S3ChangeList("r", [At("steel/a.cpd", old, 1, false), At("steel/a.cpd", Guid.NewGuid(), 2, true),
            At("wood/b.cpd", renamed, 3, true)]);

        Assert.Equal("wood/b.cpd", list.FindById(shared, null).Key);
        Assert.Equal(2, list.FindById(shared, "/steel/").Version);
        Assert.Equal("steel/a.cpd", list.FindById(old, "steel").Key);
        Assert.Equal($"steel/{old}.s3version.cpd", S3ChangeList.MirrorName(list.FindById(old, null)));
        Assert.Null(list.FindById(renamed, "steel"));
        Assert.Null(list.FindById(old, "ste"));
    }
}
