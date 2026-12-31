using Calcpad.Server.Services;
using Calcpad.Server.Services.S3;
using Microsoft.Extensions.DependencyInjection;

namespace Calcpad.Tests;

[Collection(nameof(RemoteProviderCollection))]
public sealed class S3RemoteCleanupTests : IDisposable
{
    private readonly S3Fixture _s3 = new();

    public void Dispose() => _s3.Dispose();

    private string CacheBase => Path.Combine(_s3.Root, "s3cache");

    private string Fetch(S3RemoteFileProvider provider = null)
    {
        provider ??= _s3.Provider;
        _s3.Put("lib/sub/beam.cpd", "b = 1");
        var path = Path.Combine(provider.CacheRoot!, "lib", "sub", "beam.cpd");
        Assert.True(provider.TryEnsureLocal(path));
        return path;
    }

    private string[] CachedFiles() => Directory.Exists(CacheBase)
        ? [.. Directory.EnumerateFiles(CacheBase, "*", SearchOption.AllDirectories)
            .Where(f => Path.GetFileName(f) is not (".lock" or ".guard"))]
        : [];

    private string Folder(string name, bool locked)
    {
        var folder = Path.Combine(CacheBase, name);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "a.cpd"), "a = 1");
        if (locked)
            File.WriteAllText(Path.Combine(folder, ".lock"), "");
        return folder;
    }

    [Theory]
    [InlineData("sign-out")]
    [InlineData("expired")]
    [InlineData("replaced")]
    public void EndedSignIn_DeletesItsFiles(string how)
    {
        var path = Fetch();
        var root = _s3.Provider.CacheRoot!;

        if (how == "sign-out")
            _s3.Session.Clear();
        else if (how == "expired")
            Assert.True(_s3.Session.Expire(_s3.Session.Current!));
        else
            _s3.SignIn("alice");

        Assert.False(File.Exists(path));
        Assert.False(Directory.Exists(root));
        Assert.Empty(CachedFiles());
    }

    [Fact]
    public void UnusedProvider_MakesNoFolder()
    {
        _s3.Provider.Sweep();
        Assert.False(_s3.Provider.TryEnsureLocal(_s3.Local("lib/missing.cpd")));
        _s3.Session.Clear();
        _s3.Provider.Dispose();

        Assert.False(Directory.Exists(CacheBase));
    }

    [Fact]
    public void Dispose_DeletesTheProcessFolderAndStopsWriting()
    {
        var path = Fetch();

        _s3.Provider.Dispose();

        Assert.Empty(Directory.GetDirectories(CacheBase));
        _s3.Provider.Invalidate("lib");
        Assert.False(_s3.Provider.TryEnsureLocal(path));
        Assert.Empty(Directory.GetDirectories(CacheBase));
    }

    [Fact]
    public void Sweep_RemovesAbandonedFoldersOnly()
    {
        var path = Fetch();
        var abandoned = Folder("0123456789abcdef", locked: true);
        var oldLayout = Folder("localhost_9430", locked: false);

        using var other = new S3RemoteFileProvider(_s3.Session, CacheBase);
        var others = Fetch(other);
        other.Sweep();
        _s3.Provider.Sweep();

        Assert.False(Directory.Exists(abandoned));
        Assert.False(Directory.Exists(oldLayout));
        Assert.True(File.Exists(path));
        Assert.True(File.Exists(others));
    }

    [Fact]
    public void ConcurrentSweeps_KeepLiveFolders()
    {
        var providers = Enumerable.Range(0, 8).Select(_ => new S3RemoteFileProvider(_s3.Session, CacheBase)).ToArray();
        _s3.Put("lib/sub/beam.cpd", "b = 1");
        for (var i = 0; i < 20; i++)
            Folder($"dead{i}", locked: i % 2 == 0);

        var paths = new string[providers.Length];
        Parallel.For(0, providers.Length, new ParallelOptions { MaxDegreeOfParallelism = providers.Length }, i =>
        {
            providers[i].Sweep();
            paths[i] = Fetch(providers[i]);
            providers[i].Sweep();
        });

        Assert.All(paths, p => Assert.True(File.Exists(p)));
        Assert.Equal(providers.Length, Directory.GetDirectories(CacheBase).Length);
        foreach (var provider in providers)
            provider.Dispose();
        Assert.Empty(Directory.GetDirectories(CacheBase));
    }

    [Fact]
    public void Deletion_DoesNotFollowLinks()
    {
        // Creating links needs a privilege on Windows
        if (OperatingSystem.IsWindows())
            return;
        var outside = Path.Combine(_s3.Root, "outside");
        Directory.CreateDirectory(outside);
        var kept = Path.Combine(outside, "keep.txt");
        File.WriteAllText(kept, "keep");

        var bucket = Path.GetDirectoryName(Path.GetDirectoryName(Fetch()))!;
        var abandoned = Folder("dead", locked: true);
        foreach (var folder in (string[])[bucket, abandoned])
        {
            Directory.CreateSymbolicLink(Path.Combine(folder, "dir-link"), outside);
            File.CreateSymbolicLink(Path.Combine(folder, "file-link"), kept);
        }
        var top = Path.Combine(CacheBase, "top-link");
        Directory.CreateSymbolicLink(top, outside);

        _s3.Provider.Sweep();
        _s3.Session.Clear();
        _s3.Provider.Dispose();

        Assert.False(Directory.Exists(abandoned));
        Assert.False(Directory.Exists(bucket));
        Assert.True(Directory.Exists(top));
        Assert.Equal("keep", File.ReadAllText(kept));
    }

    [Theory]
    [InlineData("sign-out")]
    [InlineData("replaced")]
    [InlineData("stop")]
    public async Task InFlightDownload_LeavesNothing(string how)
    {
        _s3.Put("lib/beam.cpd", "b = 1");
        var path = _s3.Local("lib/beam.cpd");
        using var requested = new ManualResetEventSlim();
        using var answer = new ManualResetEventSlim();
        var serve = _s3.Server.Handle;
        _s3.Server.Handle = request =>
        {
            requested.Set();
            answer.Wait(TimeSpan.FromSeconds(10));
            return serve(request);
        };

        var download = Task.Run(() => _s3.Provider.TryEnsureLocal(path));
        Assert.True(requested.Wait(TimeSpan.FromSeconds(10)));
        if (how == "sign-out")
            _s3.Session.Clear();
        else if (how == "replaced")
            _s3.SignIn("alice");
        else
            _s3.Provider.Dispose();
        answer.Set();

        Assert.False(await download);
        Assert.False(Directory.Exists(CacheBase));
    }

    [Fact]
    public async Task SignOutDuringDownloads_LeavesNothing()
    {
        for (var i = 0; i < 8; i++)
            _s3.Put($"lib/{i}/beam.cpd", "b = 1");

        for (var round = 0; round < 20; round++)
        {
            _s3.SignIn("alice");
            var root = _s3.Provider.CacheRoot!;
            var reads = Enumerable.Range(0, 8)
                .Select(i => Task.Run(() => _s3.Provider.TryEnsureLocal(Path.Combine(root, "lib", $"{i}", "beam.cpd"))))
                .ToArray();
            Thread.Sleep(round % 10);
            _s3.Session.Clear();
            await Task.WhenAll(reads);

            Assert.False(Directory.Exists(root));
        }
    }

    [Fact]
    public async Task HostStop_DeletesTheCache()
    {
        var (app, _) = CalcpadApiService.CreateConfiguredApp(["--urls", "http://127.0.0.1:0"]);
        await using var host = app;
        await app.StartAsync();
        var session = app.Services.GetRequiredService<S3Session>();
        session.Set(_s3.Server.Url, "token", System.Text.Json.JsonSerializer.SerializeToElement(new { id = "alice" }), Guid.NewGuid());
        var path = Fetch(app.Services.GetRequiredService<S3RemoteFileProvider>());
        var processFolder = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(path))))!;

        await app.StopAsync();

        Assert.False(Directory.Exists(processFolder));
    }
}
