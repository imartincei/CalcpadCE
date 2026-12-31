using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Calcpad.Core;
using Calcpad.Highlighter.ContentResolution;
using Calcpad.S3Server.Models;
using Calcpad.Server.Controllers;
using Calcpad.Server.Services;
using Calcpad.Server.Services.S3;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using static Calcpad.Tests.S3LockApp;

namespace Calcpad.Tests;

/// <summary>Check-out, check-in, and working copies, through the local server against the S3 server.</summary>
[Collection(nameof(RemoteProviderCollection))]
public sealed class S3CheckoutTests : IAsyncLifetime
{
    private readonly string _root = Directory.CreateTempSubdirectory("calcpad-checkouts").FullName;
    private readonly S3Session _session = new();
    private S3RemoteFileProvider _provider;
    private S3LockApp _s3;
    private HttpClient _alice, _bob;
    private string _aliceId;

    private string Work => Path.Combine(_root, "work");

    public async Task InitializeAsync()
    {
        _s3 = await StartAsync();
        (_alice, _aliceId) = await _s3.AddUserAsync("alice");
        (_bob, _) = await _s3.AddUserAsync("bob");
        NewProvider();
        await SignIn();
    }

    public async Task DisposeAsync()
    {
        FileReferences.RemoteProvider = null;
        _provider.Dispose();
        await _s3.DisposeAsync();
        Directory.Delete(_root, recursive: true);
    }

    private void NewProvider()
    {
        _provider = new S3RemoteFileProvider(_session, Path.Combine(_root, "s3cache"), null, new S3WorkingCopies(Work));
        FileReferences.RemoteProvider = _provider;
    }

    private S3Controller Controller()
    {
        var context = new DefaultHttpContext();
        return new S3Controller(_session, _provider) { ControllerContext = new() { HttpContext = context } };
    }

    private async Task SignIn(string user = "alice") =>
        Assert.Equal(200, (await Call(Controller().StartSession(new(_s3.Url, user, Password)))).Status);

    private static async Task<(int Status, JsonElement Body)> Call(Task<IActionResult> action) => await action switch
    {
        ObjectResult o => (o.StatusCode ?? 200, JsonSerializer.SerializeToElement(o.Value, JsonSerializerOptions.Web)),
        ContentResult c => (c.StatusCode!.Value, c.Content is { Length: > 0 } json ? JsonDocument.Parse(json).RootElement : default),
        var other => throw new InvalidOperationException(other.ToString())
    };

    private static async Task<JsonElement> Ok(Task<IActionResult> action)
    {
        var (status, body) = await Call(action);
        Assert.True(status == 200, $"{status}: {body}");
        return body;
    }

    private static async Task<JsonElement> Refused(Task<IActionResult> action, int status, string code)
    {
        var reply = await Call(action);
        Assert.True(reply.Status == status && reply.Body.GetProperty("code").GetString() == code, $"{reply.Status}: {reply.Body}");
        return reply.Body;
    }

    private static string Text(JsonElement json, string name) => json.GetProperty(name).GetString();
    private static bool Flag(JsonElement json, string name) => json.GetProperty(name).GetBoolean();

    private Task<string> Seed(string key, string text) => Seed(key, FileMetadata.EncodeText(text, key, null));

    private async Task<string> Seed(string key, byte[] body) =>
        await ExpectAsync(HttpStatusCode.OK, _bob.PutAsync($"api/buckets/lib/objects/{key}", new ByteArrayContent(body)));

    private async Task<string> Checkout(string key = "a.cpd") =>
        Text(await Ok(Controller().Checkout(new("lib", key))), "path");

    private Task<IActionResult> Checkin(string key = "a.cpd") => Controller().Checkin(new("lib", key));

    private Task<IActionResult> Discard(string keepAs = null, bool force = false, string key = "a.cpd") =>
        Controller().Discard(new("lib", key, keepAs, force));

    private Task<IActionResult> Resolve(string choice, string hash, string keepAs = null, string key = "a.cpd") =>
        Controller().Resolve(new("lib", key, choice, hash, keepAs));

    private async Task<JsonElement> Listed() =>
        Assert.Single((await Ok(Controller().Checkouts())).GetProperty("checkouts").EnumerateArray());

    private byte[] Stored(string key = "a.cpd") => _s3.Store.Objects[key].Body;
    private string StoredText(string key = "a.cpd") => FileMetadata.DecodeText(Stored(key), key);
    private int Version(string key = "a.cpd") => int.Parse(_s3.Store.Objects[key].Meta["version"]);

    private static void Edit(string path, string from, string to) =>
        File.WriteAllBytes(path, FileMetadata.EncodeText(FileMetadata.ReadText(path).Replace(from, to), path, File.ReadAllBytes(path)));

    /// <summary>An admin releases alice's lock and bob uploads a new version.</summary>
    private async Task TakeOver(string text, string key = "a.cpd", bool keepLock = false)
    {
        await ExpectAsync(HttpStatusCode.NoContent, _s3.Admin.DeleteAsync($"api/buckets/lib/locks/{key}"));
        await ExpectAsync(HttpStatusCode.OK, _bob.PutAsync($"api/buckets/lib/locks/{key}", null));
        var request = new HttpRequestMessage(HttpMethod.Put, $"api/buckets/lib/objects/{key}")
        {
            Content = new ByteArrayContent(FileMetadata.EncodeText(text, key, null))
        };
        request.Headers.TryAddWithoutValidation("If-Match", S3ChangeList.Hash(Stored(key)));
        await ExpectAsync(HttpStatusCode.OK, _bob.SendAsync(request));
        if (keepLock)
            await ExpectAsync(HttpStatusCode.OK, _bob.PutAsync($"api/buckets/lib/locks/{key}", null));
    }

    private static bool Puts(HttpRequest request) =>
        request.Method == "PUT" && request.Path.StartsWithSegments("/api/buckets/lib/objects");

    [Theory]
    [InlineData("a.cpd")]
    [InlineData("sub/a.cpdz")]
    [InlineData("data/loads.csv")]
    public async Task CheckOut_Edit_CheckIn(string key)
    {
        await Seed(key, "a = 1\n");

        var path = await Checkout(key);

        Assert.StartsWith(Work, path);
        Assert.Equal(Stored(key), File.ReadAllBytes(path));
        Assert.False(Flag(await Listed(), "changed"));
        Assert.True(Flag(await Listed(), "lockHeld"));
        Edit(path, "a = 1", "a = 2");
        Assert.True(Flag(await Listed(), "changed"));

        var done = await Ok(Checkin(key));

        Assert.True(Flag(done, "uploaded"));
        Assert.False(Flag(done, "kept"));
        Assert.Equal(2, done.GetProperty("info").GetProperty("version").GetInt32());
        Assert.Contains("a = 2", StoredText(key));
        Assert.False(File.Exists(path));
        Assert.Empty((await Ok(Controller().Checkouts())).GetProperty("checkouts").EnumerateArray());
        await ExpectAsync(HttpStatusCode.OK, _bob.PutAsync($"api/buckets/lib/locks/{key}", null));
    }

    [Fact]
    public async Task CheckingInAnUnchangedCopy_ReleasesWithoutANewVersion()
    {
        await Seed("a.cpd", "a = 1\n");
        var path = await Checkout();

        var done = await Ok(Checkin());

        Assert.False(Flag(done, "uploaded"));
        Assert.Equal(1, Version());
        Assert.False(File.Exists(path));
        await ExpectAsync(HttpStatusCode.OK, _bob.PutAsync("api/buckets/lib/locks/a.cpd", null));
    }

    [Fact]
    public async Task CheckOut_NeverOverwritesAWorkingCopyOrAStrayFile()
    {
        await Seed("a.cpd", "a = 1\n");
        var path = await Checkout();
        File.WriteAllText(path, "mine\n");

        var again = await Ok(Controller().Checkout(new("lib", "a.cpd")));
        Assert.True(Flag(again, "existing"));
        Assert.False(Flag(again, "outdated"));
        Assert.Equal("mine\n", File.ReadAllText(path));

        await Ok(Discard(force: true));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "stray\n");
        await Checkout();
        Assert.Equal("stray\n", File.ReadAllText(Path.Combine(Path.GetDirectoryName(path)!, "a (local 1).cpd")));
    }

    [Fact]
    public async Task AnotherUsersLock_RefusesCheckOut()
    {
        await Seed("a.cpd", "a = 1\n");
        await ExpectAsync(HttpStatusCode.OK, _bob.PutAsync("api/buckets/lib/locks/a.cpd", null));

        var refused = await Refused(Controller().Checkout(new("lib", "a.cpd")), 423, "locked");

        Assert.Equal("bob", Text(refused, "lockedBy"));
        Assert.NotNull(Text(refused, "lockedAt"));
        Assert.Empty(Directory.GetFiles(Work, "*.cpd", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData("..", "a.cpd")]
    [InlineData("lib", "../a.cpd")]
    [InlineData("lib", "a//b.cpd")]
    [InlineData("lib", "")]
    public async Task BadTargets_AreRejected(string bucket, string key) =>
        Assert.Equal(400, (await Call(Controller().Checkout(new(bucket, key)))).Status);

    [Fact]
    public async Task WorkingCopies_SurviveSignOut_ServerStop_AndTheCacheSweep()
    {
        await Seed("a.cpd", "a = 1\n");
        var path = await Checkout();
        Edit(path, "a = 1", "a = 2");

        _session.Clear();
        _provider.Sweep();
        _provider.Dispose();
        NewProvider();
        _provider.Sweep();

        Assert.Contains("a = 2", File.ReadAllText(path));
        await SignIn("bob");
        Assert.Empty((await Ok(Controller().Checkouts())).GetProperty("checkouts").EnumerateArray());
        await SignIn();
        Assert.Equal(path, Text(await Listed(), "path"));
        await Ok(Checkin());
        Assert.Contains("a = 2", StoredText());
    }

    [Theory]
    [InlineData(503, 502)]
    [InlineData(401, 401)]
    public async Task AFailedCheckIn_KeepsTheCopyAndTheLock(int upstream, int status)
    {
        await Seed("a.cpd", "a = 1\n");
        var path = await Checkout();
        Edit(path, "a = 1", "a = 2");
        _s3.Fail = r => Puts(r) ? upstream : null;

        Assert.Equal(status, (await Call(Checkin())).Status);

        Assert.Contains("a = 2", File.ReadAllText(path));
        _s3.Fail = null;
        await SignIn();
        Assert.True(Flag(await Listed(), "lockHeld"));
        await Ok(Checkin());
        Assert.Equal(2, Version());
    }

    [Fact]
    public async Task Offline_CheckInAndDiscardKeepEverything()
    {
        await Seed("a.cpd", "a = 1\n");
        var path = await Checkout();
        Edit(path, "a = 1", "a = 2");
        var saved = Path.Combine(_root, "saved.cpd");
        await _s3.App.StopAsync();

        await Refused(Checkin(), 502, "unreachable");
        await Refused(Discard(force: true), 502, "unreachable");
        var error = Text(await Refused(Discard(saved), 502, "unreachable"), "error");

        Assert.Contains("lock could not be released", error);
        Assert.False(File.Exists(saved));
        Assert.Contains("a = 2", File.ReadAllText(path));
        var listed = await Listed();
        Assert.Equal(JsonValueKind.Null, listed.GetProperty("lockHeld").ValueKind);
        Assert.True(Flag(listed, "changed"));
    }

    [Theory]
    [InlineData("a.cpd")]
    [InlineData("a.cpdz")]
    [InlineData("a.csv")]
    public async Task ALostReply_IsNotAConflict(string key)
    {
        await Seed(key, "a = 1\n");
        var path = await Checkout(key);
        Edit(path, "a = 1", "a = 2");
        _s3.LoseReply = Puts;
        await Refused(Checkin(key), 502, "unreachable");
        Assert.True(File.Exists(path));
        Assert.Equal(2, Version(key));
        _s3.LoseReply = null;

        var done = await Ok(Checkin(key));

        Assert.False(Flag(done, "uploaded"));
        Assert.Equal(2, Version(key));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task ALostReply_ThenAnotherEdit_ChecksInOnTop()
    {
        await Seed("a.cpd", "a = 1\n");
        var path = await Checkout();
        Edit(path, "a = 1", "a = 2");
        _s3.LoseReply = Puts;
        await Refused(Checkin(), 502, "unreachable");
        _s3.LoseReply = null;
        Edit(path, "a = 2", "a = 3");

        await Ok(Checkin());

        Assert.Equal(3, Version());
        Assert.Contains("a = 3", StoredText());
        Assert.False(File.Exists(path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALostReply_ThenARevert_IsUploaded(bool keep)
    {
        await Seed("a.cpd", "a = 1\n");
        var path = await Checkout();
        var original = File.ReadAllBytes(path);
        Edit(path, "a = 1", "a = 2");
        _s3.LoseReply = Puts;
        await Refused(Checkin(), 502, "unreachable");
        _s3.LoseReply = null;
        File.WriteAllBytes(path, original);
        Assert.True(Flag(await Listed(), "changed"));

        var done = await Ok(Controller().Checkin(new("lib", "a.cpd", keep)));

        Assert.True(Flag(done, "uploaded"));
        Assert.Equal(3, Version());
        Assert.Contains("a = 1", StoredText());
        Assert.Equal(keep, File.Exists(path));
    }

    [Fact]
    public async Task CheckOut_OfADeletedFile_SaysSo() =>
        await Refused(Controller().Checkout(new("lib", "gone.cpd")), 409, "deleted");

    [Fact]
    public async Task AnEditWhileSending_Survives()
    {
        await Seed("a.cpd", "a = 1\n");
        var path = await Checkout();
        Edit(path, "a = 1", "a = 2");
        _s3.Fail = r =>
        {
            if (Puts(r))
                File.WriteAllText(path, "newer = 3\n");
            return null;
        };

        var done = await Ok(Checkin());

        Assert.True(Flag(done, "kept"));
        Assert.True(Flag(done, "lockHeld"));
        Assert.Equal("newer = 3\n", File.ReadAllText(path));
        Assert.True(Flag(await Listed(), "changed"));
        _s3.Fail = null;
        await Ok(Checkin());
        Assert.Contains("newer = 3", StoredText());
    }

    [Fact]
    public async Task AReleasedLock_RefusesCheckIn_AndCheckingOutAgainKeepsTheCopy()
    {
        await Seed("a.cpd", "a = 1\n");
        var path = await Checkout();
        Edit(path, "a = 1", "a = 2");
        await ExpectAsync(HttpStatusCode.NoContent, _s3.Admin.DeleteAsync("api/buckets/lib/locks/a.cpd"));

        Assert.False(Flag(await Listed(), "lockHeld"));
        await Refused(Checkin(), 423, "not_checked_out");
        await ExpectAsync(HttpStatusCode.OK, _bob.PutAsync("api/buckets/lib/locks/a.cpd", null));
        Assert.Equal("bob", Text(await Refused(Checkin(), 423, "locked"), "lockedBy"));
        await ExpectAsync(HttpStatusCode.NoContent, _bob.DeleteAsync("api/buckets/lib/locks/a.cpd"));

        Assert.False(Flag(await Ok(Controller().Checkout(new("lib", "a.cpd"))), "outdated"));
        Assert.Contains("a = 2", File.ReadAllText(path));
        await Ok(Checkin());
        Assert.Equal(2, Version());
    }

    private async Task<(string Path, string Hash, JsonElement Refusal)> Outdated(string key = "a.cpd", bool bobKeepsLock = false)
    {
        await Seed(key, "a = 1\n");
        var path = await Checkout(key);
        Edit(path, "a = 1", "mine = 2");
        await TakeOver("theirs = 3\n", key, bobKeepsLock);
        var refused = await Refused(Checkin(key), 409, "outdated");
        return (path, Text(refused.GetProperty("server"), "hash"), refused);
    }

    [Theory]
    [InlineData("a.cpd")]
    [InlineData("a.cpdz")]
    [InlineData("a.csv")]
    public async Task AMovedOnServer_IsReportedWithItsContent_EvenAfterCheckingOutAgain(string key)
    {
        var (path, hash, refused) = await Outdated(key);

        var server = refused.GetProperty("server");
        Assert.Contains("theirs = 3", Text(server, "text"));
        Assert.Equal(S3ChangeList.Hash(Stored(key)), hash);
        Assert.Equal(2, server.GetProperty("version").GetInt32());
        Assert.Equal("bob", Text(server, "updatedBy"));
        Assert.NotNull(Text(server, "updatedAt"));
        Assert.True(Flag(await Ok(Controller().Checkout(new("lib", key))), "outdated"));
        await Refused(Checkin(key), 409, "outdated");
        Assert.Contains("mine = 2", FileMetadata.ReadText(path));
        Assert.Contains("theirs = 3", StoredText(key));
    }

    [Fact]
    public async Task KeepMine_ReplacesTheSeenVersionAsANewOne()
    {
        var (path, hash, _) = await Outdated();

        await Ok(Resolve("mine", hash));
        await Ok(Checkin());

        Assert.Equal(3, Version());
        Assert.Contains("mine = 2", StoredText());
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task KeepMine_IsRefusedIfTheServerMovedOnAgain()
    {
        var (path, hash, _) = await Outdated();
        await TakeOver("third = 4\n");

        var refused = await Refused(Resolve("mine", hash), 409, "outdated");

        Assert.Contains("third = 4", Text(refused.GetProperty("server"), "text"));
        Assert.Contains("mine = 2", File.ReadAllText(path));
    }

    [Fact]
    public async Task TakeTheirs_ReplacesTheCopyAndHoldsTheLock()
    {
        var (path, hash, _) = await Outdated();

        var done = await Ok(Resolve("theirs", hash));

        Assert.True(Flag(done, "replaced"));
        Assert.Contains("theirs = 3", File.ReadAllText(path));
        Assert.False(Flag(await Listed(), "changed"));
        Assert.True(Flag(await Listed(), "lockHeld"));
    }

    [Fact]
    public async Task KeepBoth_SavesANewLocalFile_ThenTakesTheirs()
    {
        var (path, hash, _) = await Outdated();
        var saved = Path.Combine(_root, "out", "mine.cpd");
        var old = FileMetadata.TryReadFileInfo(File.ReadAllText(path));

        await Ok(Resolve("both", hash, saved));

        var info = FileMetadata.TryReadFileInfo(File.ReadAllText(saved));
        Assert.Contains("mine = 2", File.ReadAllText(saved));
        Assert.NotEqual(FileMetadata.GetString(old, "baseId"), FileMetadata.GetString(info, "baseId"));
        Assert.NotEqual(FileMetadata.GetString(old, "id"), FileMetadata.GetString(info, "id"));
        Assert.Contains("theirs = 3", File.ReadAllText(path));
    }

    [Fact]
    public async Task UnderAnotherUsersLock_OnlyKeepBothSaves()
    {
        var (path, hash, refused) = await Outdated(bobKeepsLock: true);
        Assert.Equal("bob", Text(refused, "lockedBy"));
        var saved = Path.Combine(_root, "mine.cpd");

        Assert.Equal("bob", Text(await Refused(Resolve("mine", hash), 423, "locked"), "lockedBy"));
        await Refused(Resolve("theirs", hash), 423, "locked");
        var done = await Ok(Resolve("both", hash, saved));

        Assert.False(Flag(done, "replaced"));
        Assert.Equal("bob", Text(done, "lockedBy"));
        Assert.Contains("mine = 2", File.ReadAllText(saved));
        Assert.Contains("mine = 2", File.ReadAllText(path));
    }

    [Fact]
    public async Task KeepAs_NeverOverwrites_NorUsesAnS3Folder()
    {
        var (path, hash, _) = await Outdated();
        var existing = Path.Combine(_root, "existing.cpd");
        File.WriteAllText(existing, "keep\n");

        await Refused(Resolve("both", hash, existing), 409, "exists");
        await Refused(Resolve("both", hash, Path.Combine(Work, "x.cpd")), 400, "bad_path");
        await Refused(Resolve("both", hash, Path.Combine(_root, "s3cache", "x.cpd")), 400, "bad_path");
        await Refused(Resolve("both", hash, "relative.cpd"), 400, "bad_path");
        await Refused(Resolve("both", hash, Path.Combine(_root, "x.txt")), 400, "bad_path");

        Assert.Equal("keep\n", File.ReadAllText(existing));
        Assert.Contains("mine = 2", File.ReadAllText(path));
    }

    [Theory]
    [InlineData("unchanged")]
    [InlineData("force")]
    [InlineData("keepAs")]
    public async Task Discard_ReleasesAndDeletes(string how)
    {
        await Seed("a.cpd", "a = 1\n");
        var path = await Checkout();
        var saved = Path.Combine(_root, "saved.cpd");
        if (how != "unchanged")
        {
            Edit(path, "a = 1", "a = 2");
            await Refused(Discard(), 409, "changed");
            Assert.True(File.Exists(path));
            Assert.True(Flag(await Listed(), "lockHeld"));
        }

        await Ok(Discard(how == "keepAs" ? saved : null, how == "force"));

        Assert.False(File.Exists(path));
        Assert.Equal(how == "keepAs", File.Exists(saved));
        Assert.Equal(1, Version());
        await ExpectAsync(HttpStatusCode.OK, _bob.PutAsync("api/buckets/lib/locks/a.cpd", null));
    }

    [Fact]
    public async Task Discard_AfterTheLockWasReleased_LeavesTheNewOwnersLock()
    {
        await Seed("a.cpd", "a = 1\n");
        var path = await Checkout();
        await ExpectAsync(HttpStatusCode.NoContent, _s3.Admin.DeleteAsync("api/buckets/lib/locks/a.cpd"));
        await ExpectAsync(HttpStatusCode.OK, _bob.PutAsync("api/buckets/lib/locks/a.cpd", null));

        await Ok(Discard());

        Assert.False(File.Exists(path));
        Assert.Contains("bob", await ExpectAsync(HttpStatusCode.OK, _bob.GetAsync("api/buckets/lib/locks")));
    }

    /// <summary>A checked-out worksheet beside files that are only in the bucket.</summary>
    private async Task<(string Path, string Id)> CheckoutWithReferences(string key = "job/main.cpd")
    {
        var part = JsonDocument.Parse(await Seed("job/inc/part.cpd", "p = 42\n")).RootElement;
        await Seed("job/byid.cpd", "q = 7\n");
        await Seed("job/data/loads.csv", "1,2\n");
        await Seed("job/logo.png", "png"u8.ToArray());
        await Seed(key, "x = 1\n");
        return (await Checkout(key), Text(part, "id"));
    }

    private static string References(string id) =>
        $"#include ./inc/part.cpd\n#include ./inc/{id}\n#read M from ./data/loads.csv\n'<img src=\"logo.png\">\np\nM\n";

    [Theory]
    [InlineData("job/main.cpd")]
    [InlineData("job/main.cpdz")]
    public async Task RelativeAndIdReferences_ResolveAgainstTheBucket(string key)
    {
        var (path, id) = await CheckoutWithReferences(key);
        var content = References(id);

        var run = new CalcpadService().Convert(content, sourceFilePath: path);
        var lint = new ContentResolver().GetStagedContent(content, path);
        var portable = PortableWorksheet.Build(content, path);
        var package = PortablePackage.Build(content, path);

        Assert.Empty(run.Errors);
        Assert.Contains("42", run.Html);
        Assert.Contains($"src=\"{_provider.CacheRoot!.Replace('\\', '/')}/lib/job/logo.png\"", run.Html);
        Assert.Equal(2, lint.Stage2.Lines.Count(l => l.Trim() == "p = 42"));
        Assert.Empty(portable.Errors);
        Assert.Contains("p = 42", portable.Content);
        Assert.Contains("data:text/csv", portable.Content);
        Assert.Empty(package.Errors);
        var names = new ZipArchive(new MemoryStream(package.Zip!)).Entries.Select(e => e.Name).ToList();
        Assert.Contains("part.cpd", names);
        Assert.Contains("loads.csv", names);
        Assert.Contains("logo.png", names);
    }

    [Theory]
    [InlineData("images/p.png", "job/images/p.png", "./images/p.png")]
    [InlineData("../shared/p q.svg", "shared/p q.svg", "../shared/p q.svg")]
    [InlineData("/top/p.jpg", "top/p.jpg", "../top/p.jpg")]
    public async Task APastedImage_IsUploadedAndShown(string path, string key, string src)
    {
        await Seed("job/main.cpd", "x = 1\n");
        var copy = await Checkout("job/main.cpd");

        var reply = await Ok(Controller().UploadImage(new(copy, path, "png"u8.ToArray())));

        Assert.Equal((key, src), (Text(reply, "key"), Text(reply, "src")));
        Assert.Equal("png"u8.ToArray(), Stored(key));
        var content = $"'<img src=\"{src}\">\n";
        var shown = $"src=\"{_provider.CacheRoot!.Replace('\\', '/')}/lib/{key}\"";
        Assert.Contains(shown, new CalcpadService().Convert(content, sourceFilePath: copy).Html);
        Assert.Contains(shown, PortableWorksheet.Build(content, copy).Content);
        Assert.Equal(1, Version("job/main.cpd"));
    }

    [Fact]
    public async Task APastedImage_InTheTopFolder()
    {
        await Seed("a.cpd", "x = 1\n");
        var reply = await Ok(Controller().UploadImage(new(await Checkout(), "images/p.png", "png"u8.ToArray())));
        Assert.Equal("./images/p.png", Text(reply, "src"));
    }

    [Fact]
    public async Task APastedImage_NeverReplacesAFile()
    {
        await Seed("a.cpd", "x = 1\n");
        await Seed("images/p.png", "old"u8.ToArray());
        var copy = await Checkout();

        await Refused(Controller().UploadImage(new(copy, "images/p.png", "new"u8.ToArray())), 409, "exists");

        Assert.Equal("old"u8.ToArray(), Stored("images/p.png"));
    }

    [Theory]
    [InlineData("../p.png")]
    [InlineData("p.cpd")]
    [InlineData("it's.png")]
    [InlineData("")]
    public async Task APastedImage_NeedsAnImagePathInTheBucket(string path)
    {
        await Seed("a.cpd", "x = 1\n");
        Assert.Equal(400, (await Call(Controller().UploadImage(new(await Checkout(), path, "png"u8.ToArray())))).Status);
    }

    [Fact]
    public async Task APastedImage_NeedsACheckedOutWorksheet()
    {
        await Seed("a.cpd", "x = 1\n");
        var copy = await Checkout();
        var request = new S3Controller.ImageRequest(copy, "p.png", "png"u8.ToArray());

        Assert.Equal(400, (await Call(Controller().UploadImage(request with { SourceFilePath = Path.Combine(_root, "a.cpd") }))).Status);
        await SignIn("bob");
        Assert.Equal(400, (await Call(Controller().UploadImage(request))).Status);
    }

    [Fact]
    public async Task RelativeOutputs_StayBesideTheCopy()
    {
        var (path, _) = await CheckoutWithReferences();
        var folder = Path.GetDirectoryName(path)!;

        var run = new CalcpadService().Convert("M = [3; 4]\n#write M to out.csv\n#read N from out.csv\nN\n",
            sourceFilePath: path, write: true);

        Assert.Empty(run.Errors);
        Assert.True(File.Exists(Path.Combine(folder, "out.csv")));
        Assert.DoesNotContain(Directory.GetFiles(_root, "out.csv", SearchOption.AllDirectories), p => !p.StartsWith(Work));
    }

    private Task<IActionResult> Sync(string key = "a.cpd") => Controller().Checkin(new("lib", key, Keep: true));

    private void RefusesOthersLock(string key) =>
        ExpectAsync(HttpStatusCode.Locked, _bob.PutAsync($"api/buckets/lib/locks/{key}", null)).GetAwaiter().GetResult();

    [Theory]
    [InlineData("a.cpd")]
    [InlineData("a.cpdz")]
    [InlineData("a.csv")]
    public async Task Sync_UploadsAndStaysCheckedOut(string key)
    {
        await Seed(key, "a = 1\n");
        var path = await Checkout(key);
        Assert.False(Flag(await Ok(Sync(key)), "uploaded"));
        Edit(path, "a = 1", "a = 2");

        var done = await Ok(Sync(key));

        Assert.True(Flag(done, "uploaded"));
        Assert.True(Flag(done, "kept"));
        Assert.True(Flag(done, "lockHeld"));
        Assert.False(Flag(done, "changed"));
        Assert.Equal(key != "a.csv", Flag(done, "replaced"));
        Assert.Equal(Stored(key), File.ReadAllBytes(path));
        Assert.False(Flag(await Listed(), "changed"));
        Assert.Equal(2, (await Listed()).GetProperty("baseVersion").GetInt32());
        RefusesOthersLock(key);
        Assert.False(Flag(await Ok(Sync(key)), "uploaded"));
        RefusesOthersLock(key);

        Edit(path, "a = 2", "a = 3");
        await Ok(Checkin(key));
        Assert.Equal(3, Version(key));
    }

    [Theory]
    [InlineData("a.cpd")]
    [InlineData("a.cpdz")]
    public async Task ASaveDuringSync_Survives_WithTheNewFooter(string key)
    {
        await Seed(key, "a = 1\n");
        var path = await Checkout(key);
        Edit(path, "a = 1", "a = 2");
        _s3.Fail = r =>
        {
            if (Puts(r))
                Edit(path, "a = 2", "a = 3");
            return null;
        };

        var done = await Ok(Sync(key));

        _s3.Fail = null;
        Assert.True(Flag(done, "replaced"));
        Assert.True(Flag(done, "changed"));
        var text = FileMetadata.ReadText(path);
        Assert.Contains("a = 3", text);
        Assert.Equal(FileMetadata.GetString(FileMetadata.TryReadFileInfo(StoredText(key)), "id"),
            FileMetadata.GetString(FileMetadata.TryReadFileInfo(text), "id"));
        await Ok(Checkin(key));
        Assert.Contains("a = 3", StoredText(key));
    }

    [Fact]
    public async Task Sync_AfterALostReply_AndWhenOutdated()
    {
        await Seed("a.cpd", "a = 1\n");
        var path = await Checkout();
        Edit(path, "a = 1", "a = 2");
        _s3.LoseReply = Puts;
        await Refused(Sync(), 502, "unreachable");
        _s3.LoseReply = null;

        Assert.False(Flag(await Ok(Sync()), "uploaded"));
        Assert.Equal(2, Version());
        Assert.Equal(Stored(), File.ReadAllBytes(path));

        await TakeOver("theirs = 3\n");
        await Refused(Sync(), 409, "outdated");
    }

    private string Sheet => Path.Combine(_root, "w.cpd");

    private static readonly string Written = $"3{Environment.NewLine}4{Environment.NewLine}";

    private static string Write(string target, string values = "3; 4", string command = "write") =>
        $"M = [{values}]\n#{command} M to {target}\n";

    private (string Html, string Errors) Run(string content, string path = null)
    {
        var run = new CalcpadService().Convert(content, sourceFilePath: path ?? Sheet, write: true);
        return (run.Html, string.Join('\n', run.Errors.Select(e => $"{e.SourceLine}: {e.Message}")));
    }

    private const string Data = "{s3:lib}/job/data.csv";
    private const string Key = "job/data.csv";

    private async Task<List<JsonElement>> Pending() =>
        (await Ok(Controller().Checkouts())).GetProperty("checkouts").EnumerateArray()
            .Where(c => c.GetProperty("kind").GetString() == "output").ToList();

    [Fact]
    public async Task ANewOutput_IsHeldUntilUploaded()
    {
        Assert.Equal("", Run(Write(Data)).Errors);

        Assert.False(_s3.Store.Objects.ContainsKey(Key));
        var entry = Assert.Single(await Pending());
        Assert.False(Flag(entry, "replaces"));
        Assert.False(Flag(entry, "lockHeld"));
        Assert.Equal(Sheet, Text(entry, "writtenBy"));
        Assert.NotNull(Text(entry, "writtenAt"));
        await Refused(Controller().Checkout(new("lib", Key)), 409, "pending_output");

        var done = await Ok(Checkin(Key));

        Assert.True(Flag(done, "uploaded"));
        Assert.False(Flag(done, "kept"));
        Assert.Equal(Written, Encoding.UTF8.GetString(Stored(Key)));
        Assert.Empty(await Pending());
    }

    [Fact]
    public async Task AnOutputMatchingTheServer_IsNotPending()
    {
        await Seed(Key, Encoding.UTF8.GetBytes(Written));

        Assert.Equal("", Run(Write(Data)).Errors);

        Assert.Empty(await Pending());
        Assert.Empty(Run(Write(Data, "5; 6")).Errors);
        Assert.Single(await Pending());
        Assert.Equal("", Run(Write(Data)).Errors);
        Assert.Empty(await Pending());
    }

    [Fact]
    public async Task AnExistingFile_IsReplacedUnderALockThatIsReleased()
    {
        await Seed(Key, "1\n"u8.ToArray());
        Assert.Empty(Run($"#read N from {Data}\n" + Write(Data)).Errors);
        Assert.True(Flag(Assert.Single(await Pending()), "replaces"));
        await Refused(Controller().Checkout(new("lib", Key)), 409, "pending_output");

        await Ok(Checkin(Key));

        Assert.Equal(2, Version(Key));
        await ExpectAsync(HttpStatusCode.OK, _bob.PutAsync($"api/buckets/lib/locks/{Key}", null));
    }

    [Fact]
    public async Task AnOutput_IsRefusedWhenLockedOrOutdated_ThenResolved()
    {
        await Seed(Key, "1\n"u8.ToArray());
        Assert.Empty(Run($"#read N from {Data}\n" + Write(Data)).Errors);
        await ExpectAsync(HttpStatusCode.OK, _bob.PutAsync($"api/buckets/lib/locks/{Key}", null));
        Assert.Equal("bob", Text(await Refused(Checkin(Key), 423, "locked"), "lockedBy"));
        await TakeOver("2\n", Key);

        var refused = await Refused(Checkin(Key), 409, "outdated");

        var hash = Text(refused.GetProperty("server"), "hash");
        await Ok(Resolve("mine", hash, key: Key));
        await Ok(Checkin(Key));
        Assert.Equal(Written, Encoding.UTF8.GetString(Stored(Key)));
    }

    [Fact]
    public async Task AnUnknownBase_IsOutdated_AndTheirsDropsTheOutput()
    {
        await Seed(Key, "1\n"u8.ToArray());
        _s3.Fail = _ => 503;
        Assert.Equal("", Run(Write(Data)).Errors);
        _s3.Fail = null;

        var refused = await Refused(Checkin(Key), 409, "outdated");
        await Ok(Resolve("theirs", Text(refused.GetProperty("server"), "hash"), key: Key));

        Assert.Empty(await Pending());
        Assert.Equal("1\n", Encoding.UTF8.GetString(Stored(Key)));
    }

    [Fact]
    public async Task AWriteOnlyWorksheet_FetchesTheChangeListOnce()
    {
        await Seed(Key, "1\n"u8.ToArray());
        var requests = 0;
        _s3.Fail = _ =>
        {
            Interlocked.Increment(ref requests);
            return null;
        };
        Assert.Equal("", Run(Write(Data)).Errors);
        Assert.Equal(1, requests);

        _provider.Invalidate("lib");
        Assert.Equal("", Run(Write(Data, "5; 6") + Write("{s3:lib}/job/new.csv")).Errors);
        Assert.Equal(1, requests);

        _s3.Fail = null;
        await Ok(Checkin(Key));
        Assert.Equal(2, Version(Key));
    }

    [Fact]
    public async Task AnUnreachableServer_StillTakesTheWrite_WithAnUnknownBase()
    {
        await Seed(Key, "1\n"u8.ToArray());
        await _s3.App.StopAsync();

        Assert.Equal("", Run(Write(Data)).Errors);

        var entry = Assert.Single(await Pending());
        Assert.Equal(JsonValueKind.Null, entry.GetProperty("baseVersion").ValueKind);
        Assert.True(File.Exists(Text(entry, "path")));
    }

    [Fact]
    public async Task AFailedOutputUpload_ReleasesTheLock()
    {
        await Seed(Key, "1\n"u8.ToArray());
        Assert.Empty(Run($"#read N from {Data}\n" + Write(Data)).Errors);
        _s3.Fail = r => Puts(r) ? 503 : null;

        await Refused(Checkin(Key), 502, "unreachable");

        _s3.Fail = null;
        await SignIn();
        await ExpectAsync(HttpStatusCode.OK, _bob.PutAsync($"api/buckets/lib/locks/{Key}", null));
        Assert.Single(await Pending());
    }

    [Theory]
    [InlineData("upload")]
    [InlineData("rewrite")]
    [InlineData("discard")]
    public async Task ALockLeftByAFailedOutputUpload_IsReleasedLater(string then)
    {
        await Seed(Key, "1\n"u8.ToArray());
        Assert.Empty(Run($"#read N from {Data}\n" + Write(Data)).Errors);
        _s3.Fail = r => Puts(r) || r.Method == "DELETE" ? 503 : null;
        await Refused(Checkin(Key), 502, "unreachable");
        _s3.Fail = null;
        await SignIn();
        await ExpectAsync(HttpStatusCode.Locked, _bob.PutAsync($"api/buckets/lib/locks/{Key}", null));

        if (then == "rewrite")
            Assert.Empty(Run(Write(Data, "7; 8")).Errors);
        await Ok(then == "discard" ? Discard(force: true, key: Key) : Checkin(Key));

        Assert.Empty(await Pending());
        await ExpectAsync(HttpStatusCode.OK, _bob.PutAsync($"api/buckets/lib/locks/{Key}", null));
    }

    [Fact]
    public async Task AnOutputUpload_KeepsALockFromElsewhere()
    {
        await Seed(Key, "1\n"u8.ToArray());
        Assert.Empty(Run($"#read N from {Data}\n" + Write(Data)).Errors);
        await ExpectAsync(HttpStatusCode.OK, _alice.PutAsync($"api/buckets/lib/locks/{Key}", null));

        await Ok(Checkin(Key));

        Assert.Equal(2, Version(Key));
        await ExpectAsync(HttpStatusCode.Locked, _bob.PutAsync($"api/buckets/lib/locks/{Key}", null));
    }

    [Fact]
    public async Task AWriteDuringCheckOut_ChangesTheCheckedOutCopy()
    {
        await Seed(Key, "1\n"u8.ToArray());
        Task<string> write = null;
        _s3.Fail = r =>
        {
            if (r.Method == "GET" && r.Path.StartsWithSegments("/api/buckets/lib/objects"))
                write ??= Task.Run(() => Run(Write(Data)).Errors);
            if (write is not null)
                Thread.Sleep(200);
            return null;
        };

        var path = await Checkout(Key);

        _s3.Fail = null;
        Assert.Equal("", await write);
        Assert.Equal("checkout", Text(await Listed(), "kind"));
        Assert.Equal(Written, File.ReadAllText(path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWriteAsACheckOutEnds_BecomesPending(bool append)
    {
        await Seed(Key, "1\n"u8.ToArray());
        await Checkout(Key);
        var mirror = Path.Combine(_provider.CacheRoot, "lib", Key);
        var ended = false;

        _provider.WriteOutput(mirror, Sheet, append, temp =>
        {
            File.AppendAllText(temp, "2\n");
            if (!ended)
                Discard(force: true, key: Key).GetAwaiter().GetResult();
            ended = true;
        });

        var path = Text(Assert.Single(await Pending()), "path");
        Assert.Equal(append ? "1\n2\n" : "2\n", File.ReadAllText(path));
    }

    [Fact]
    public async Task AnOutputRewrittenDuringUpload_StaysPending()
    {
        Assert.Equal("", Run(Write(Data)).Errors);
        _s3.Fail = r =>
        {
            if (Puts(r))
                Assert.Empty(Run(Write(Data, "7; 8")).Errors);
            return null;
        };

        var done = await Ok(Checkin(Key));

        _s3.Fail = null;
        Assert.True(Flag(done, "kept"));
        Assert.Equal(Written, Encoding.UTF8.GetString(Stored(Key)));
        Assert.Single(await Pending());
        await Ok(Checkin(Key));
        Assert.Contains("7", Encoding.UTF8.GetString(Stored(Key)));
        Assert.Equal(2, Version(Key));
    }

    [Fact]
    public async Task Append_StartsFromTheServer_AndOnlyTheWriterReadsIt()
    {
        await Seed(Key, "1\n"u8.ToArray());

        Assert.Empty(Run(Write(Data, command: "append")).Errors);

        var path = Text(Assert.Single(await Pending()), "path");
        Assert.Equal("1\n" + Written, File.ReadAllText(path));
        var read = $"#read N from {Data}\nn = n_rows(N)\n";
        Assert.Empty(Run(read).Errors);
        await Ok(Checkin(Key));
        Assert.Equal("1\n" + Written, Encoding.UTF8.GetString(Stored(Key)));
    }

    [Fact]
    public async Task Readers_OtherThanTheWriter_GetTheServersVersion()
    {
        await Seed(Key, "1\n"u8.ToArray());
        Assert.Equal("", Run(Write(Data)).Errors);
        var read = $"#read N from {Data}\n";
        var embedded = (string content) => Encoding.UTF8.GetString(Convert.FromBase64String(
            content.Split("base64,", 2)[1].Split(['@', ' ', '!', '\n', '\r'], 2)[0]));

        Assert.Equal(Written, embedded(PortableWorksheet.Build(read, Sheet).Content));
        Assert.Equal("1\n", embedded(PortableWorksheet.Build(read, Path.Combine(_root, "other.cpd")).Content));
    }

    [Fact]
    public async Task AWriteToACheckedOutDataFile_ChangesThatCopy()
    {
        await Seed(Key, "1\n"u8.ToArray());
        var path = await Checkout(Key);

        Assert.Equal("", Run(Write(Data)).Errors);

        Assert.Equal(Written, File.ReadAllText(path));
        Assert.Empty(await Pending());
        Assert.True(Flag(await Listed(), "changed"));
    }

    [Fact]
    public async Task OutputsFromAWorkingCopy_AreListed_AndTheMirrorIsUntouched()
    {
        var (path, _) = await CheckoutWithReferences();
        await Seed("job/inc/writer.cpd", "M = [3; 4]\n#write M to from_include.csv\n");

        Assert.Empty(Run("#include ./inc/writer.cpd\n" + Write("out.csv"), path).Errors);

        var pending = await Pending();
        Assert.Equal(["job/from_include.csv", "job/out.csv"], pending.Select(p => Text(p, "key")));
        Assert.All(pending, p => Assert.Equal("lib/job/main.cpd", Text(p, "writtenBy")));
        Assert.DoesNotContain(Directory.GetFiles(Path.Combine(_root, "s3cache"), "*.csv", SearchOption.AllDirectories),
            p => Path.GetFileName(p) is "out.csv" or "from_include.csv");
        Assert.NotEmpty(Run(Write("main.cpd"), path).Errors);
        Assert.NotEmpty(Run(Write("{s3:lib}/job/main.cpd"), path).Errors);
    }

    [Fact]
    public async Task Export_CollapsesAnS3Output()
    {
        var exported = PortableWorksheet.Build(Write(Data), Sheet);
        var package = PortablePackage.Build(Write(Data), Sheet);

        Assert.Empty(exported.Errors);
        Assert.Contains("#write M to data.csv", exported.Content);
        Assert.Empty(package.Errors);
        await Task.CompletedTask;
    }

    [Theory]
    [InlineData("data.xlsx")]
    [InlineData("data.xlsm")]
    public async Task AnUnchangedWorkbook_IsNotPending(string name)
    {
        var target = $"{{s3:lib}}/{name}";
        Assert.Empty(Run(Write(target)).Errors);
        await Ok(Checkin(name));

        Assert.Empty(Run(Write(target)).Errors);

        Assert.Empty(await Pending());
    }

    [Fact]
    public async Task Outputs_NeedASignIn_SurviveIt_AndAreDiscardedByForce()
    {
        Assert.Equal("", Run(Write(Data)).Errors);
        _session.Clear();
        Assert.NotEmpty(Run(Write(Data, "9")).Errors);
        await SignIn();
        Assert.Single(await Pending());

        await Refused(Discard(key: Key), 409, "changed");
        await Ok(Discard(force: true, key: Key));

        Assert.Empty(await Pending());
    }

    [Fact]
    public async Task SignedOut_AnyWorksheetReadsAPendingOutput()
    {
        var (path, _) = await CheckoutWithReferences();
        Assert.Empty(Run(Write("out.csv"), path).Errors);
        var other = Path.Combine(Path.GetDirectoryName(path)!, "other.cpd");
        const string Read = "#read N from out.csv\n";
        _session.Clear();

        Assert.Empty(Run(Read, path).Errors);
        Assert.Empty(Run(Read, other).Errors);
    }

    [Fact]
    public async Task AnotherAddressOfTheServer_FindsTheSameCopies()
    {
        await Seed("a.cpd", "a = 1\n");
        var path = await Checkout();
        // Another process
        NewProvider();
        var url = _s3.Url.Replace("127.0.0.1", "localhost");
        Assert.NotEqual(_s3.Url, url);

        Assert.Equal(200, (await Call(Controller().StartSession(new(url, "alice", Password)))).Status);

        Assert.Equal(path, Text(await Listed(), "path"));
        Edit(path, "a = 1", "a = 2");
        await Ok(Checkin());
        Assert.Equal(2, Version());
    }

    [Fact]
    public async Task TheServerId_SurvivesARestart()
    {
        async Task<string> Id()
        {
            using var client = new HttpClient();
            var reply = await client.PostAsJsonAsync(_s3.Url + "api/auth/login", new { username = "alice", password = Password });
            return Text(await reply.Content.ReadFromJsonAsync<JsonElement>(), "serverId");
        }
        var id = await Id();
        await _s3.RestartAsync();

        Assert.True(Guid.TryParse(id, out _));
        Assert.Equal(id, await Id());
    }

    private static void BlockWrites(string recordPath, bool block)
    {
        if (OperatingSystem.IsWindows())
            File.SetAttributes(recordPath, block ? FileAttributes.ReadOnly : FileAttributes.Normal);
        else
            File.SetUnixFileMode(Path.GetDirectoryName(recordPath)!, block
                ? UnixFileMode.UserRead | UnixFileMode.UserExecute
                : UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private string RecordFile() => Assert.Single(Directory.GetFiles(Work, "*.json", SearchOption.AllDirectories));

    [Fact]
    public async Task KeepBoth_NeverDeletesTheSavedFileAfterTheOverwrite()
    {
        var (path, hash, _) = await Outdated();
        var saved = Path.Combine(_root, "mine.cpd");
        var record = RecordFile();
        BlockWrites(record, true);
        try
        {
            await Refused(Resolve("both", hash, saved), 500, "io");
        }
        finally
        {
            BlockWrites(record, false);
        }

        Assert.Contains("theirs = 3", File.ReadAllText(path));
        Assert.Contains("mine = 2", File.ReadAllText(saved));
    }

    [Fact]
    public async Task ARetry_NeverReplacesAVersionUploadedInBetween()
    {
        await Seed("a.cpd", "a = 1\n");
        var path = await Checkout();
        Edit(path, "a = 1", "a = 2");
        _s3.LoseReply = Puts;
        await Refused(Checkin(), 502, "unreachable");
        _s3.LoseReply = null;
        Edit(path, "a = 2", "a = 3");
        _s3.Fail = r =>
        {
            if (r.Method == "PUT" && r.Path.StartsWithSegments("/api/buckets/lib/locks"))
                _s3.Store.PutDirect("a.cpd", "theirs = 4\n");
            return null;
        };

        await Refused(Checkin(), 409, "outdated");

        _s3.Fail = null;
        Assert.Equal("theirs = 4\n", Encoding.UTF8.GetString(Stored()));
        Assert.Contains("a = 3", File.ReadAllText(path));
        await ExpectAsync(HttpStatusCode.OK, _bob.PutAsync("api/buckets/lib/locks/a.cpd", null));
    }

    [Fact]
    public async Task AByteOrderMark_IsNotAChange_AndCanBeDropped()
    {
        byte[] body = [0xEF, 0xBB, 0xBF, .. "a = 1\n"u8];
        await Seed("a.cpd", body);
        var path = await Checkout();
        Assert.False(Flag(await Listed(), "changed"));
        Assert.False(Flag(await Ok(Checkin()), "uploaded"));

        await Checkout();
        File.WriteAllText(path, FileMetadata.ReadText(path).TrimStart('\uFEFF'), new UTF8Encoding(false));
        await Ok(Checkin());

        Assert.Contains("a = 1", StoredText());
        Assert.False(File.Exists(path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WorkLeftAside_IsRecovered_WithoutOverwriting(bool saved)
    {
        await Seed("a.cpd", "a = 1\n");
        var path = await Checkout();
        var record = RecordFile();
        var aside = $"{record[..^5]}.{Guid.NewGuid():N}.aside";
        File.Move(path, aside);
        if (saved)
            File.WriteAllText(path, "newer\n");

        await Listed();

        Assert.False(File.Exists(aside));
        var recovered = saved ? Path.Combine(Path.GetDirectoryName(path)!, "a (local 1).cpd") : path;
        Assert.Contains("a = 1", File.ReadAllText(recovered));
        if (saved)
            Assert.Equal("newer\n", File.ReadAllText(path));
    }

    [Fact]
    public async Task TwoServersOnOneFolder_DontWorkOnACopyAtOnce()
    {
        await Seed("a.cpd", "a = 1\n");
        await Checkout();
        var other = new S3WorkingCopies(Work) { BusyAfter = TimeSpan.FromMilliseconds(200) };
        var mine = _provider.WorkingCopies;
        var copy = mine.Locate(_session.Current!, "lib", "a.cpd")!;

        using (await mine.LockAsync(copy))
            Assert.Null(await other.LockAsync(copy));
        using var held = await other.LockAsync(copy);
        Assert.NotNull(held);

        _provider.Dispose();
        _provider = new S3RemoteFileProvider(_session, Path.Combine(_root, "s3cache"), null,
            new S3WorkingCopies(Work) { BusyAfter = TimeSpan.FromMilliseconds(200) });
        FileReferences.RemoteProvider = _provider;
        await Refused(Checkin(), 409, "busy");
        Assert.True(File.Exists(copy.Path));
    }

    [Fact]
    public async Task AnUnreadableRecord_DoesNotHideTheOthers()
    {
        await Seed("a.cpd", "a = 1\n");
        await Seed("b.cpd", "b = 1\n");
        await Checkout();
        var broken = Path.Combine(Path.GetDirectoryName(RecordFile())!, "broken.json");
        File.WriteAllText(broken, "{");

        var listed = (await Ok(Controller().Checkouts())).GetProperty("checkouts").EnumerateArray().ToList();

        Assert.Equal(2, listed.Count);
        Assert.Single(listed, c => c.GetProperty("key").GetString() == "a.cpd");
        Assert.Contains("broken.json", Text(Assert.Single(listed, c => c.GetProperty("key").ValueKind == JsonValueKind.Null), "error"));
    }

    private Task Demote(bool byGrant) => ExpectAsync(byGrant ? HttpStatusCode.NoContent : HttpStatusCode.OK, byGrant
        ? _s3.Admin.PutAsJsonAsync("api/buckets/lib/grants", new { userId = _aliceId, role = (int)UserRole.Viewer })
        : _s3.Admin.PutAsJsonAsync($"api/users/{_aliceId}", new { role = (int)UserRole.Viewer }));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LosingWriteAccess_DropsTheLock_AndKeepsTheCopy(bool byGrant)
    {
        await Seed("a.cpd", "a = 1\n");
        var path = await Checkout();
        Edit(path, "a = 1", "a = 2");

        await Demote(byGrant);

        await ExpectAsync(HttpStatusCode.OK, _bob.PutAsync("api/buckets/lib/locks/a.cpd", null));
        await ExpectAsync(HttpStatusCode.NoContent, _bob.DeleteAsync("api/buckets/lib/locks/a.cpd"));
        await SignIn();
        await Refused(Checkin(), 403, "forbidden");
        Assert.True(File.Exists(path));
        await Ok(Discard(force: true));
        await ExpectAsync(HttpStatusCode.OK, _bob.PutAsync("api/buckets/lib/locks/a.cpd", null));
    }

    [Fact]
    public async Task ALockOnAGoneKey_DoesNotBlockAnUpload()
    {
        await Seed("a.cpd", "a = 1\n");
        await Checkout();
        _s3.Store.Objects.TryRemove("a.cpd", out _);

        await Seed("a.cpd", "b = 2\n");

        Assert.Contains("b = 2", StoredText());
    }

    [Fact]
    public async Task Upload_NeverReplacesAnExistingKey_EvenUnderTheCallersLock()
    {
        await Seed("a.cpd", "a = 1\n");
        await Checkout();

        await Refused(Controller().Upload(new("lib", "a.cpd", "a = 2\n", null)), 409, "exists");

        Assert.Contains("a = 1", StoredText());
    }

    [Fact]
    public void FilesInNoS3Folder_AreUntouched()
    {
        var folder = Path.Combine(_root, "plain");
        Directory.CreateDirectory(folder);

        Assert.Equal(Path.Combine(folder, "x.cpd"), FileReferences.Redirect(Path.Combine(folder, "x.cpd")));
        Assert.Null(FileReferences.OutputError(Path.Combine(folder, "x.csv"), "x.csv"));
        var run = new CalcpadService().Convert("'<img src=\"a.png\">\n", sourceFilePath: Path.Combine(folder, "w.cpd"));
        Assert.Contains("src=\"a.png\"", run.Html);
    }
}
