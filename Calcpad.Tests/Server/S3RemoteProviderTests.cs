using Calcpad.Core;
using Calcpad.Server.Services.S3;

namespace Calcpad.Tests;

[Collection(nameof(RemoteProviderCollection))]
public sealed class S3RemoteProviderTests : IDisposable
{
    private readonly S3Fixture _s3 = new();

    public void Dispose() => _s3.Dispose();

    [Theory]
    [InlineData(408, true)]
    [InlineData(429, true)]
    [InlineData(500, true)]
    [InlineData(503, true)]
    [InlineData(400, false)]
    [InlineData(403, false)]
    [InlineData(404, false)]
    public void Path_StatusDecidesWhetherTheCopyIsUsed(int status, bool usesCopy)
    {
        _s3.Put("lib/beam.cpd", "b = 1");
        Assert.True(_s3.Refetch("lib/beam.cpd"));
        var path = _s3.Local("lib/beam.cpd");

        _s3.Status = status;

        Assert.Equal(usesCopy, _s3.Refetch("lib/beam.cpd"));
        Assert.Equal(usesCopy, File.Exists(path));
        Assert.True(_s3.Session.IsConnected);
    }

    [Theory]
    [InlineData(403)]
    [InlineData(404)]
    public void DeniedList_DropsEveryCopyInTheBucket(int status)
    {
        _s3.Put("lib/beam.cpd", "b = 1");
        _s3.Put("lib/sub/other.cpd", "c = 1");
        _s3.Put("job/kept.cpd", "d = 1");
        _s3.Refetch("lib/beam.cpd");
        _s3.Refetch("lib/sub/other.cpd");
        _s3.Refetch("job/kept.cpd");

        _s3.Status = status;
        Assert.False(_s3.Refetch("lib/beam.cpd"));
        _s3.Status = 500;

        Assert.False(_s3.Refetch("lib/sub/other.cpd"));
        Assert.False(File.Exists(_s3.Local("lib/sub/other.cpd")));
        Assert.True(_s3.Refetch("job/kept.cpd"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Redirect_SendsTheWholeBodyAgain(bool stream)
    {
        var body = Enumerable.Range(0, 200_000).Select(i => (byte)i).ToArray();
        _s3.Server.Handle = r =>
        {
            if (r.RawUrl != "/first")
                return new FakeResponse(200);
            var redirect = new FakeResponse(307);
            redirect.Headers["Location"] = "/second";
            return redirect;
        };
        using var request = new HttpRequestMessage(HttpMethod.Put, new Uri(_s3.Server.Url, "first"))
        {
            Content = stream ? new StreamContent(new MemoryStream(body)) : new ByteArrayContent(body)
        };

        using var response = await S3Session.SendAsync(request, TimeSpan.FromSeconds(10));

        Assert.True(response.IsSuccessStatusCode);
        Assert.Equal(body, _s3.Server.Requests.Single(r => r.RawUrl == "/second").Body);
    }

    [Fact]
    public void Unauthorized_SignsOutAndDropsTheCopies()
    {
        _s3.Put("lib/beam.cpd", "b = 1");
        _s3.Put("lib/other.cpd", "c = 1");
        _s3.Refetch("lib/beam.cpd");
        _s3.Refetch("lib/other.cpd");
        var beam = _s3.Local("lib/beam.cpd");
        var other = _s3.Local("lib/other.cpd");

        _s3.Status = 401;

        Assert.False(_s3.Refetch("lib/beam.cpd"));
        Assert.False(_s3.Session.IsConnected);
        Assert.Null(_s3.Provider.CacheRoot);
        Assert.False(File.Exists(beam));
        Assert.False(File.Exists(other));
    }

    [Fact]
    public void Unauthorized_DuringARender_LeavesNoCopiesForLaterIncludes()
    {
        FileReferences.RemoteProvider = _s3.Provider;
        _s3.Put("lib/a.cpd", "a = 1\n");
        _s3.Put("lib/b.cpd", "b = 2\n");
        _s3.Refetch("lib/a.cpd");
        _s3.Refetch("lib/b.cpd");
        _s3.Time.Advance(TimeSpan.FromSeconds(3));
        _s3.Status = 401;

        var parser = new MacroParser { Include = (f, _) => File.ReadAllText(f) };
        parser.Parse("#LibraryPath {s3:lib}\n#include {library}/a.cpd\n#include {library}/b.cpd\n", out var expanded, null, 0, false);

        Assert.DoesNotContain("a = 1", expanded);
        Assert.DoesNotContain("b = 2", expanded);
    }

    [Fact]
    public void Id_UnauthorizedReturnsNull()
    {
        var id = _s3.Put("lib/beam.cpd", "b = 1");
        var folder = _s3.Local("lib");
        Assert.NotNull(_s3.Provider.ResolveId(folder, id));

        _s3.Status = 401;
        _s3.Time.Advance(TimeSpan.FromSeconds(3));

        Assert.Null(_s3.Provider.ResolveId(folder, id));
        Assert.False(_s3.Session.IsConnected);
    }

    [Theory]
    [InlineData(403)]
    [InlineData(404)]
    public void Id_DeniedRemovesTheCopy(int status)
    {
        var id = _s3.Put("lib/beam.cpd", "b = 1");
        var path = _s3.Provider.ResolveId(_s3.Local("lib"), id)!;

        _s3.Status = status;
        _s3.Time.Advance(TimeSpan.FromSeconds(3));

        Assert.Null(_s3.Provider.ResolveId(_s3.Local("lib"), id));
        Assert.False(File.Exists(path));
    }

    [Theory]
    [InlineData(500)]
    [InlineData(null)]
    public void Offline_UsesCopiesByPathAndById(int? status)
    {
        var id = _s3.Put("lib/beam.cpd", "b = 1");
        var path = _s3.Provider.ResolveId(_s3.Local("lib"), id);
        Assert.NotNull(path);

        _s3.Time.Advance(TimeSpan.FromSeconds(3));
        if (status is null)
            _s3.Server.Dispose();
        else
            _s3.Status = status;

        Assert.True(_s3.Provider.TryEnsureLocal(path));
        Assert.Equal(path, _s3.Provider.ResolveId(_s3.Local("lib"), id));
        Assert.False(_s3.Provider.TryEnsureLocal(_s3.Local("lib/never.cpd")));
        Assert.Null(_s3.Provider.ResolveId(_s3.Local("lib"), Guid.NewGuid()));
    }

    [Fact]
    public void SecondUser_DoesNotSeeTheFirstUsersCopies()
    {
        var id = _s3.Put("lib/beam.cpd", "b = 1");
        var alices = _s3.Provider.ResolveId(_s3.Local("lib"), id)!;

        _s3.SignIn("bob");
        _s3.Status = 503;

        Assert.NotEqual(alices, _s3.Local("lib/beam.cpd"));
        Assert.False(_s3.Provider.TryEnsureLocal(alices));
        Assert.False(_s3.Provider.TryEnsureLocal(_s3.Local("lib/beam.cpd")));
        Assert.Null(_s3.Provider.ResolveId(_s3.Local("lib"), id));
    }

    [Fact]
    public void SessionChange_ChecksAgain()
    {
        _s3.Put("lib/beam.cpd", "b = 1");
        var path = _s3.Local("lib/beam.cpd");
        _s3.Provider.TryEnsureLocal(path);
        _s3.Provider.TryEnsureLocal(path);
        Assert.Equal(2, _s3.Hits);

        _s3.Session.Clear();
        _s3.SignIn("alice");
        _s3.Status = 403;

        Assert.False(_s3.Provider.TryEnsureLocal(_s3.Local("lib/beam.cpd")));
        Assert.Equal(3, _s3.Hits);
    }

    [Fact]
    public void VersionCopy_SitsBesideTheLatest_AndIsChecked()
    {
        var id = _s3.Put("lib/steel/beam.cpd", "v = 1");
        _s3.Put("lib/steel/beam.cpd", "v = 2");

        var path = _s3.Provider.ResolveId(_s3.Local("lib"), id)!;

        Assert.Equal(_s3.Local("lib/steel"), Path.GetDirectoryName(path));
        Assert.Equal($"{id}.s3version.cpd", Path.GetFileName(path));
        Assert.Equal("v = 1", File.ReadAllText(path));

        var before = _s3.Hits;
        _s3.Time.Advance(TimeSpan.FromSeconds(3));
        Assert.True(_s3.Provider.TryEnsureLocal(path));
        Assert.Equal(before + 1, _s3.Hits);

        _s3.Time.Advance(TimeSpan.FromSeconds(3));
        _s3.Status = 403;
        Assert.False(_s3.Provider.TryEnsureLocal(path));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void ObjectNamedLikeAGuid_IsRefreshed()
    {
        var key = $"lib/{Guid.NewGuid()}.cpd";
        _s3.Put(key, "v = 1");
        _s3.Refetch(key);
        _s3.Put(key, "v = 2");

        Assert.True(_s3.Refetch(key));
        Assert.Equal("v = 2", File.ReadAllText(_s3.Local(key)));
    }

    [Fact]
    public void EqualHash_IsNotDownloadedAgain()
    {
        _s3.NoIds = true;
        _s3.Put("lib/beam.cpd", "v = 1");
        Assert.True(_s3.Refetch("lib/beam.cpd"));
        Assert.True(_s3.Refetch("lib/beam.cpd"));
        Assert.Equal(1, _s3.Downloads);
        Assert.StartsWith("\"", _s3.Server.Requests[^1].Headers["If-None-Match"]);

        _s3.Put("lib/beam.cpd", "v = 2");

        Assert.True(_s3.Refetch("lib/beam.cpd"));
        Assert.Equal(2, _s3.Downloads);
        Assert.Equal("v = 2", File.ReadAllText(_s3.Local("lib/beam.cpd")));
    }

    [Fact]
    public void Upload_IsSeenByTheNextRead()
    {
        _s3.Put("lib/beam.cpd", "v = 1");
        Assert.True(_s3.Provider.TryEnsureLocal(_s3.Local("lib/beam.cpd")));
        _s3.Put("lib/beam.cpd", "v = 2");

        _s3.Provider.Invalidate("lib");

        Assert.True(_s3.Provider.TryEnsureLocal(_s3.Local("lib/beam.cpd")));
        Assert.Equal("v = 2", File.ReadAllText(_s3.Local("lib/beam.cpd")));
    }

    [Fact]
    public void KeyWaitingForItsHash_IsReadDirectly()
    {
        _s3.Put("lib/beam.cpd", "v = 1");
        _s3.Pending.Add("lib/beam.cpd");

        Assert.True(_s3.Provider.TryEnsureLocal(_s3.Local("lib/beam.cpd")));
        Assert.True(_s3.Provider.TryEnsureLocal(_s3.Local("lib/beam.cpd")));
        Assert.Equal(1, _s3.Downloads);

        // Listed once hashed, and the copy already matches
        _s3.Pending.Clear();
        Assert.True(_s3.Refetch("lib/beam.cpd"));
        Assert.Equal(1, _s3.Downloads);
    }

    [Fact]
    public void DamagedDownload_IsRetriedOnce()
    {
        _s3.Put("lib/beam.cpd", "v = 1");
        _s3.Corrupt = 1;

        Assert.True(_s3.Provider.TryEnsureLocal(_s3.Local("lib/beam.cpd")));
        Assert.Equal("v = 1", File.ReadAllText(_s3.Local("lib/beam.cpd")));
        Assert.Equal(2, _s3.Downloads);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DownloadThatNeverMatches_IsNotKept(bool hadCopy)
    {
        _s3.Put("lib/beam.cpd", "v = 1");
        if (hadCopy)
            Assert.True(_s3.Refetch("lib/beam.cpd"));
        _s3.Put("lib/beam.cpd", "v = 2");
        _s3.Corrupt = 2;

        Assert.False(_s3.Refetch("lib/beam.cpd"));
        Assert.False(File.Exists(_s3.Local("lib/beam.cpd")));
    }

    [Fact]
    public void RemovedObject_IsNotServedFromTheCache()
    {
        var id = _s3.Put("lib/beam.cpd", "v = 1");
        Assert.True(_s3.Refetch("lib/beam.cpd"));
        _s3.Objects.Clear();

        Assert.False(_s3.Refetch("lib/beam.cpd"));
        Assert.False(File.Exists(_s3.Local("lib/beam.cpd")));
        Assert.Null(_s3.Provider.ResolveId(_s3.Local("lib"), id));
    }

    [Fact]
    public void Ids_AreResolvedFromTheList()
    {
        var first = _s3.Put("lib/steel/beam.cpd", "v = 1");
        var second = _s3.Put("lib/steel/beam.cpd", "v = 2");
        var baseId = _s3.Objects["lib/steel/beam.cpd"].BaseId;

        Assert.Equal(_s3.Local("lib/steel/beam.cpd"), _s3.Provider.ResolveId(_s3.Local("lib"), baseId));
        Assert.Equal(_s3.Local("lib/steel/beam.cpd"), _s3.Provider.ResolveId(_s3.Local("lib/steel"), second));
        Assert.EndsWith($"{first}.s3version.cpd", _s3.Provider.ResolveId(_s3.Local("lib"), first));
        Assert.Null(_s3.Provider.ResolveId(_s3.Local("lib/wood"), baseId));
        Assert.Equal("/api/buckets/lib/changes", _s3.Urls[0]);
        Assert.Equal(1, _s3.Urls.Count(u => u.EndsWith("/changes")));
        Assert.DoesNotContain(_s3.Urls, u => u.Contains("/ids/") && !u.Contains("/content"));
    }

    [Fact]
    public void ManyIncludes_CostOneListPerRender()
    {
        FileReferences.RemoteProvider = _s3.Provider;
        var worksheet = "";
        for (var i = 0; i < 20; i++)
        {
            _s3.Put($"lib/{i}.cpd", $"a{i} = {i}\n");
            worksheet += $"#include {{s3:lib}}/{i}.cpd\n";
        }
        void Render()
        {
            var parser = new MacroParser { Include = (f, _) => File.ReadAllText(f) };
            parser.Parse(worksheet, out var expanded, null, 0, false);
            Assert.Contains("a19 = 19", expanded);
        }

        Render();
        Assert.Equal(21, _s3.Hits);

        Render();
        Assert.Equal(21, _s3.Hits);

        _s3.Time.Advance(TimeSpan.FromSeconds(3));
        Render();
        Assert.Equal(22, _s3.Hits);
    }

    [Fact]
    public void SilentServer_IsGivenUpOnQuickly()
    {
        _s3.Put("lib/beam.cpd", "v = 1");
        Assert.True(_s3.Refetch("lib/beam.cpd"));
        using var release = new ManualResetEventSlim();
        _s3.Server.Handle = _ =>
        {
            release.Wait(TimeSpan.FromSeconds(30));
            return new(503);
        };

        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.True(_s3.Refetch("lib/beam.cpd"));
        watch.Stop();
        release.Set();

        Assert.InRange(watch.Elapsed.TotalSeconds, 4, 15);
    }

    [Fact]
    public void SlowDownload_ThatKeepsMoving_Finishes()
    {
        var text = "v = 1 'abcdefgh\n";
        _s3.Put("lib/beam.cpd", text);
        var serve = _s3.Server.Handle;
        _s3.Server.Handle = request =>
        {
            var reply = serve(request);
            if (request.RawUrl.EndsWith("/changes"))
                return reply;
            var slow = new FakeResponse(reply.Status, reply.Body) { Trickle = (4, TimeSpan.FromSeconds(2)) };
            foreach (var (name, value) in reply.Headers)
                slow.Headers[name] = value;
            return slow;
        };

        Assert.True(_s3.Provider.TryEnsureLocal(_s3.Local("lib/beam.cpd")));
        Assert.Equal(text, File.ReadAllText(_s3.Local("lib/beam.cpd")));
    }

    [Fact]
    public void AnswerThatIsNotAChangeList_IsNotWritten()
    {
        _s3.Server.Handle = _ => new(200, "<html></html>"u8.ToArray());

        Assert.False(_s3.Provider.TryEnsureLocal(_s3.Local("lib/beam.cpd")));
        Assert.False(File.Exists(_s3.Local("lib/beam.cpd")));
    }

    [Fact]
    public void LongNames_AreMirrored()
    {
        var key = $"lib/{new string('a', 246)}.cpd";
        _s3.Put(key, "v = 1");

        Assert.True(_s3.Refetch(key));
    }

    [Fact]
    public void StaleFileWhereAFolderIsNeeded_IsReplaced()
    {
        _s3.Put("lib/a", "old");
        Assert.True(_s3.Refetch("lib/a"));
        _s3.Put("lib/a/b/c.cpd", "new");

        Assert.True(_s3.Refetch("lib/a/b/c.cpd"));
        Assert.Equal("new", File.ReadAllText(_s3.Local("lib/a/b/c.cpd")));
    }

    [Fact]
    public void DeniedCopyThatCannotBeDeleted_IsNotAvailable()
    {
        _s3.Put("lib/beam.cpd", "b = 1");
        Assert.True(_s3.Refetch("lib/beam.cpd"));
        var path = _s3.Local("lib/beam.cpd");
        var folder = Path.GetDirectoryName(path)!;
        using var open = OperatingSystem.IsWindows() ? File.OpenRead(path) : null;
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);

        try
        {
            _s3.Status = 403;
            Assert.False(_s3.Refetch("lib/beam.cpd"));
            Assert.True(File.Exists(path));

            _s3.Status = 503;
            Assert.False(_s3.Refetch("lib/beam.cpd"));
        }
        finally
        {
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public void AFileNamedLikeAFormerFolder_IsRead()
    {
        _s3.Put("lib/steel/beam.cpd", "b = 1");
        Assert.True(_s3.Refetch("lib/steel/beam.cpd"));
        _s3.Objects.Clear();
        _s3.Put("lib/steel", "a file now");

        Assert.True(_s3.Refetch("lib/steel"));

        Assert.Equal("a file now", File.ReadAllText(_s3.Local("lib/steel")));
    }

    [Fact]
    public void KeysDifferingInCase_AreSeparate()
    {
        _s3.Put("lib/Beam.cpd", "b = 1");

        Assert.False(_s3.Provider.TryEnsureLocal(_s3.Local("lib/beam.cpd")));
        Assert.True(_s3.Provider.TryEnsureLocal(_s3.Local("lib/Beam.cpd")));
    }

    [Theory]
    [InlineData("../../../x.cpd", null)]
    [InlineData("a/../../x.cpd", null)]
    [InlineData("/etc/x.cpd", null)]
    [InlineData("..\\..\\x.cpd", null)]
    [InlineData("x.cpd", "../../x")]
    [InlineData("x.cpd", "not-a-guid")]
    public void Id_EntryThatCouldEscape_IsRejected(string key, string id)
    {
        var baseId = Guid.NewGuid();
        var latest = id is not null;
        _s3.Listed = [new S3Change(key, "0", id ?? Guid.NewGuid().ToString(), baseId.ToString(), 1, latest)];
        var wanted = latest ? baseId : Guid.Parse(_s3.Listed[0].Id);

        Assert.Null(_s3.Provider.ResolveId(_s3.Local("lib"), wanted));
        Assert.False(Directory.Exists(_s3.Root));
    }

    [Fact]
    public void Id_DriveLetterKey_StaysInTheBucket()
    {
        var id = Guid.NewGuid();
        _s3.Listed = [new S3Change("C:/x.cpd", "0", id.ToString(), Guid.NewGuid().ToString(), 1, false)];

        var path = _s3.Provider.ResolveId(_s3.Local("lib"), id);

        // Windows rejects it, elsewhere "C:" is an ordinary folder name
        Assert.True(path is null || path.StartsWith(_s3.Local("lib") + Path.DirectorySeparatorChar));
    }

    [Fact]
    public void Backoff_SkipsTheServerUntilTheNextSignIn()
    {
        _s3.Put("lib/a.cpd", "a = 1");
        _s3.Put("lib/b.cpd", "b = 1");
        _s3.Refetch("lib/a.cpd");
        _s3.Refetch("lib/b.cpd");

        _s3.Status = 503;
        _s3.Refetch("lib/a.cpd");
        var hits = _s3.Hits;

        Assert.True(_s3.Refetch("lib/b.cpd"));
        Assert.False(_s3.Provider.TryEnsureLocal(_s3.Local("lib/c.cpd")));
        Assert.Equal(hits, _s3.Hits);

        _s3.SignIn("alice");
        _s3.Status = null;
        Assert.True(_s3.Provider.TryEnsureLocal(_s3.Local("lib/b.cpd")));
        Assert.Equal(hits + 2, _s3.Hits);
    }

    [Fact]
    public void ConcurrentReads_FetchOnce()
    {
        _s3.Put("lib/beam.cpd", "b = 1");
        var path = _s3.Local("lib/beam.cpd");

        Parallel.For(0, 16, _ => Assert.True(_s3.Provider.TryEnsureLocal(path)));

        Assert.Equal(2, _s3.Hits);
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!));
    }
}
