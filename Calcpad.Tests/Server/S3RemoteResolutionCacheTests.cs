using Calcpad.Core;
using Calcpad.Server.Services;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Internal;

namespace Calcpad.Tests;

[Collection(nameof(RemoteProviderCollection))]
public sealed class S3RemoteResolutionCacheTests : IDisposable
{
    private readonly S3Fixture _s3 = new();
    private readonly Clock _clock = new();
    private readonly MemoryCache _memory;
    private readonly ContentResolutionCache _cache;

    public S3RemoteResolutionCacheTests()
    {
        _memory = new MemoryCache(new MemoryCacheOptions { Clock = _clock });
        _cache = new ContentResolutionCache(_memory, new RuntimeTraceCache(), _s3.Session, _s3.Provider);
        FileReferences.RemoteProvider = _s3.Provider;
    }

    public void Dispose()
    {
        _memory.Dispose();
        _s3.Dispose();
    }

    [Fact]
    public void SessionChange_DropsEarlierResults()
    {
        _s3.Put("lib/a.cpd", "a = 1\n");
        _s3.Session.Clear();
        var content = "#include {s3:lib}/a.cpd\n";
        var offline = _cache.GetOrResolve(content, null);

        _s3.SignIn("alice");
        var online = _cache.GetOrResolve(content, null);

        Assert.NotSame(offline, online);
        Assert.Contains("a = 1", string.Join('\n', online.Stage2.Lines));
    }

    [Theory]
    [InlineData("#include missing.cpd\n")]
    [InlineData("#include ./11111111-0000-0000-0000-000000000000\n")]
    [InlineData("#read M from ./11111111-0000-0000-0000-000000000000\n")]
    public void ResultsThatCanChangeLocally_Expire(string content)
    {
        var first = _cache.GetOrResolve(content, null);
        Assert.Same(first, _cache.GetOrResolve(content, null));

        _clock.UtcNow += TimeSpan.FromSeconds(31);

        Assert.NotSame(first, _cache.GetOrResolve(content, null));
    }

    [Fact]
    public void OrdinaryResults_StayCached()
    {
        var first = _cache.GetOrResolve("a = 1\n", null);

        _clock.UtcNow += TimeSpan.FromSeconds(31);

        Assert.Same(first, _cache.GetOrResolve("a = 1\n", null));
    }

    private static string Lines(Calcpad.Highlighter.ContentResolution.StagedResolvedContent staged) =>
        string.Join('\n', staged.Stage2.Lines);

    [Theory]
    [InlineData("#include {s3:lib}/a.cpd\n")]
    [InlineData("#LibraryPath {s3:lib}\n#include {library}/a.cpd\n")]
    [InlineData("#LibraryPath {s3:lib}\n#include {library}/BASE\n")]
    public void S3Results_ChangeOnlyWithTheChangeList(string template)
    {
        _s3.Put("lib/a.cpd", "a = 1\n");
        var content = template.Replace("BASE", _s3.Objects["lib/a.cpd"].BaseId.ToString());
        var first = _cache.GetOrResolve(content, null);
        Assert.Contains("a = 1", Lines(first));
        var downloads = _s3.Downloads;

        _clock.UtcNow += TimeSpan.FromSeconds(31);
        _s3.Time.Advance(TimeSpan.FromSeconds(31));
        Assert.Same(first, _cache.GetOrResolve(content, null));
        Assert.Equal(downloads, _s3.Downloads);

        _s3.Put("lib/a.cpd", "a = 2\n");
        _s3.Time.Advance(TimeSpan.FromSeconds(3));

        Assert.Contains("a = 2", Lines(_cache.GetOrResolve(content, null)));
    }

    [Fact]
    public void Upload_ShowsInTheNextResult()
    {
        _s3.Put("lib/a.cpd", "a = 1\n");
        var content = "#include {s3:lib}/a.cpd\n";
        _cache.GetOrResolve(content, null);

        _s3.Put("lib/a.cpd", "a = 2\n");
        _s3.Provider.Invalidate("lib");

        Assert.Contains("a = 2", Lines(_cache.GetOrResolve(content, null)));
    }

    [Fact]
    public void MissingS3File_AppearsWhenItIsAdded()
    {
        var content = "#include {s3:lib}/a.cpd\n";
        var first = _cache.GetOrResolve(content, null);
        _clock.UtcNow += TimeSpan.FromSeconds(31);
        Assert.Same(first, _cache.GetOrResolve(content, null));

        _s3.Put("lib/a.cpd", "a = 1\n");
        _s3.Time.Advance(TimeSpan.FromSeconds(3));

        Assert.Contains("a = 1", Lines(_cache.GetOrResolve(content, null)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FailedDownload_IsTriedAgainAfterTheShortExpiry(bool hasOldCopy)
    {
        var content = "#include {s3:lib}/a.cpd\n";
        if (hasOldCopy)
        {
            _s3.Put("lib/a.cpd", "a = 0\n");
            _cache.GetOrResolve(content, null);
        }
        _s3.Put("lib/a.cpd", "a = 1\n");
        _s3.Time.Advance(TimeSpan.FromSeconds(3));
        var serve = _s3.Server.Handle;
        _s3.Server.Handle = r => r.RawUrl.EndsWith("/changes") ? serve(r) : new(500);
        var failed = _cache.GetOrResolve(content, null);
        Assert.DoesNotContain("a = 1", Lines(failed));

        _s3.Server.Handle = serve;
        _clock.UtcNow += TimeSpan.FromSeconds(31);
        _s3.Time.Advance(TimeSpan.FromSeconds(31));

        Assert.Contains("a = 1", Lines(_cache.GetOrResolve(content, null)));
    }

    [Fact]
    public void LocalRootId_BesideAnS3Reference_Expires()
    {
        _s3.Put("lib/a.cpd", "a = 1\n");
        Directory.CreateDirectory(Path.Combine(_s3.Root, "local"));
        var content = "#LibraryPath ./local\n#include {s3:lib}/a.cpd\n#read M from {library}/11111111-0000-0000-0000-000000000000\n";
        var sheet = Path.Combine(_s3.Root, "sheet.cpd");
        var first = _cache.GetOrResolve(content, sheet);
        Assert.Contains("a = 1", Lines(first));

        _clock.UtcNow += TimeSpan.FromSeconds(31);

        Assert.NotSame(first, _cache.GetOrResolve(content, sheet));
    }

    [Fact]
    public void UnreachableServer_KeepsTheResult()
    {
        _s3.Put("lib/a.cpd", "a = 1\n");
        var content = "#include {s3:lib}/a.cpd\n";
        var first = _cache.GetOrResolve(content, null);

        _s3.Status = 503;
        _s3.Time.Advance(TimeSpan.FromSeconds(3));

        Assert.Same(first, _cache.GetOrResolve(content, null));
    }

    private sealed class Clock : ISystemClock
    {
        public DateTimeOffset UtcNow { get; set; } = DateTimeOffset.UtcNow;
    }
}
