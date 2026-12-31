using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Calcpad.Core;
using Calcpad.Highlighter.ContentResolution;
using Calcpad.Highlighter.Linter;
using Calcpad.S3Server.Data;
using Calcpad.S3Server.Models;
using Calcpad.Server.Controllers;
using Calcpad.Server.Services;
using Calcpad.Server.Services.S3;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Calcpad.Tests.S3LockApp;

namespace Calcpad.Tests;

/// <summary>Modules, their approval, personal buckets, and replacing files, on the real S3 server.</summary>
[Collection(nameof(RemoteProviderCollection))]
public sealed class S3ModuleTests : IAsyncLifetime
{
    private const string Lib = "api/buckets/lib/";

    private readonly string _root = Directory.CreateTempSubdirectory("calcpad-modules").FullName;
    private readonly S3Session _session = new();
    private S3RemoteFileProvider _provider;
    private S3LockApp _s3;
    private HttpClient _alice, _bob, _vera;

    public async Task InitializeAsync()
    {
        _s3 = await StartAsync();
        (_alice, _) = await _s3.AddUserAsync("alice");
        (_bob, var bob) = await _s3.AddUserAsync("bob");
        (_vera, _) = await _s3.AddUserAsync("vera", UserRole.Viewer);
        await Expect(200, _s3.Admin.PutAsJsonAsync($"api/users/{bob}", new { isQa = true }));
        _provider = new S3RemoteFileProvider(_session, Path.Combine(_root, "s3cache"), null, new S3WorkingCopies(Path.Combine(_root, "work")));
        FileReferences.RemoteProvider = _provider;
        Assert.IsType<OkObjectResult>(await Controller().StartSession(new(_s3.Url, "alice", Password)));
    }

    public async Task DisposeAsync()
    {
        FileReferences.RemoteProvider = null;
        _provider.Dispose();
        await _s3.DisposeAsync();
        Directory.Delete(_root, recursive: true);
    }

    private S3Controller Controller() =>
        new(_session, _provider) { ControllerContext = new() { HttpContext = new DefaultHttpContext() } };

    private static async Task<JsonElement> Expect(int status, Task<HttpResponseMessage> request, string code = null)
    {
        var body = await ExpectAsync((HttpStatusCode)status, request);
        var json = body.Length == 0 ? default : JsonDocument.Parse(body).RootElement;
        if (code is not null)
            Assert.Equal(code, json.GetProperty("code").GetString());
        return json;
    }

    private static string Text(JsonElement json, string name) => json.GetProperty(name).GetString();

    private static Task<HttpResponseMessage> Put(HttpClient user, string route, string body, params (string, string)[] headers)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, Lib + (route.StartsWith("modules/") ? route : "objects/" + route)) { Content = new ByteArrayContent(Encoding.UTF8.GetBytes(body)) };
        foreach (var (name, value) in headers)
            request.Headers.TryAddWithoutValidation(name, value);
        return user.SendAsync(request);
    }

    private static Task<HttpResponseMessage> Mark(HttpClient user, string id, string stage, string note = null, bool approved = true) =>
        user.PutAsJsonAsync($"{Lib}submissions/{id}/{stage}", new { approved, note });

    private static Task<HttpResponseMessage> Post(HttpClient user, string id, string action) =>
        user.PostAsync($"{Lib}submissions/{id}/{action}", null);

    private async Task<string> Submit(string text, string key = "beam.cpd", string basedOn = null, HttpClient user = null) =>
        Text(await Expect(200, basedOn is null ? Put(user ?? _alice, "modules/" + key, text)
            : Put(user ?? _alice, "modules/" + key, text, ("If-Match", $"\"{basedOn}\""))), "id");

    private async Task Approve(string id)
    {
        await Expect(204, Mark(_vera, id, "testing"));
        await Expect(204, Mark(_bob, id, "vetting"));
        await Expect(200, Post(_s3.Admin, id, "approve"));
    }

    private async Task<string> Module(string text, string key = "beam.cpd", string basedOn = null)
    {
        var id = await Submit(text, key, basedOn);
        await Approve(id);
        return id;
    }

    /// <summary>Runs a worksheet that includes <paramref name="reference"/>.</summary>
    private (string Html, string Lint, List<string> Errors) Include(string reference = "beam.cpd")
    {
        _provider.Invalidate("lib");
        var content = $"#include {{s3:lib}}/{reference}\n";
        var path = Path.Combine(_root, "main.cpd");
        var run = new CalcpadService().Convert(content, sourceFilePath: path);
        return (run.Html, string.Join('\n', new ContentResolver().GetStagedContent(content, path).Stage2.Lines),
            [.. run.Errors.Select(e => e.Message)]);
    }

    /// <summary>A write straight to Garage, which the server sees at its next look at the file.</summary>
    private async Task Tamper(string key, string text, params (string, string)[] metadata)
    {
        _s3.Store.PutDirect(key, text, metadata);
        await _alice.GetAsync(Lib + "meta/" + key);
    }

    [Fact]
    public async Task AVersion_IsOnlyUsedOnceItIsTestedVettedAndApproved()
    {
        var id = await Submit("x = 41 + 1\n");

        Assert.NotEmpty(Include().Errors);
        Assert.Empty(Include(id).Errors);
        await Expect(409, Post(_s3.Admin, id, "approve"), "not_vetted");
        await Expect(204, Mark(_vera, id, "testing", "AI review, AI e2e, and by hand"));
        await Expect(409, Post(_s3.Admin, id, "approve"), "not_vetted");
        await Expect(403, Mark(_vera, id, "vetting"));
        await Expect(204, Mark(_bob, id, "vetting"));
        await Expect(403, Post(_bob, id, "approve"));

        var waiting = Assert.Single((await Expect(200, _vera.GetAsync(Lib + "submissions"))).EnumerateArray());
        Assert.Equal("AI review, AI e2e, and by hand", Text(waiting.GetProperty("testing").GetProperty("reviews")[0], "note"));
        Assert.Equal("bob", Text(waiting.GetProperty("vetting").GetProperty("reviews")[0], "by"));

        var approved = await Expect(200, Post(_s3.Admin, id, "approve"));
        Assert.Equal((id, "module", "admin"), (Text(approved, "id"), Text(approved, "type"), Text(approved, "approvedBy")));
        var (html, lint, errors) = Include();
        Assert.Empty(errors);
        Assert.Contains("42", html);
        Assert.Contains("x = 41 + 1", lint);
        Assert.Empty((await Expect(200, _vera.GetAsync(Lib + "submissions"))).EnumerateArray());
        Assert.Equal("vera", Text((await Expect(200, _vera.GetAsync($"{Lib}ids/{id}/reviews"))).GetProperty("testing").GetProperty("reviews")[0], "by"));
        Assert.DoesNotContain(_s3.Store.Objects.Keys, k => k.StartsWith(".versions/"));
    }

    [Fact]
    public async Task Testing_IsApprovedBeforeVetting_AndChangesStartOver()
    {
        async Task Statuses(string id, string testing, string vetting)
        {
            var reviews = await Expect(200, _vera.GetAsync($"{Lib}ids/{id}/reviews"));
            Assert.Equal((testing, vetting), (Text(reviews.GetProperty("testing"), "status"), Text(reviews.GetProperty("vetting"), "status")));
        }
        var first = await Submit("x = 1\n");
        await Statuses(first, "pending", "pending");
        await Expect(409, Mark(_bob, first, "vetting"), "not_tested");
        await Expect(400, Mark(_vera, first, "testing", approved: false));
        await Expect(204, Mark(_vera, first, "testing", "Wrong factor", approved: false));
        await Expect(204, Mark(_alice, first, "testing"));
        await Statuses(first, "changes_requested", "pending");
        await Expect(409, Mark(_bob, first, "vetting"), "not_tested");

        await Expect(204, Mark(_vera, first, "testing"));
        await Expect(204, Mark(_bob, first, "vetting"));
        await Statuses(first, "approved", "approved");
        await Expect(204, Mark(_vera, first, "testing", "Found another", approved: false));
        await Statuses(first, "changes_requested", "pending");
        await Expect(204, Mark(_vera, first, "testing"));
        await Expect(409, Post(_s3.Admin, first, "approve"), "not_vetted");
        await Expect(204, Mark(_bob, first, "vetting", "State the code edition", approved: false));
        await Statuses(first, "approved", "changes_requested");
        await Expect(409, Post(_s3.Admin, first, "approve"), "not_vetted");

        var second = await Submit("x = 2\n", basedOn: null);
        await Statuses(second, "pending", "pending");
        await Expect(409, Mark(_bob, second, "vetting"), "not_tested");
        await Approve(second);
    }

    [Fact]
    public async Task ASubmitterWithQaRights_CantVetTheirOwnVersion()
    {
        var id = await Submit("x = 1\n", user: _bob);
        await Expect(403, Mark(_bob, id, "vetting"));
        await Expect(204, Mark(_bob, id, "testing"));
        await Expect(204, _bob.DeleteAsync($"{Lib}submissions/{id}/testing"));
        await Expect(403, Put(_vera, "modules/x.cpd", "x = 1\n"));
    }

    [Fact]
    public async Task AModule_CantBeChangedInPlace()
    {
        var id = await Module("x = 1\n");

        await Expect(409, _alice.PutAsync(Lib + "locks/beam.cpd", null), "module");
        await Expect(409, Put(_alice, "beam.cpd", "x = 2\n", ("If-Match", $"\"{id}\"")), "module");
        await Expect(409, Put(_alice, "beam.cpd", "x = 2\n", ("If-None-Match", "*")), "module");
        await Expect(409, Put(_s3.Admin, "beam.cpd", "x = 2\n", ("If-Match", $"\"{id}\""), ("X-Calcpad-Replace", "true")), "module");
        await Expect(409, _alice.DeleteAsync(Lib + "objects/beam.cpd"), "module");
        Assert.Contains("x = 1", Include().Lint);

        await Expect(204, _s3.Admin.DeleteAsync(Lib + "objects/beam.cpd"));
        Assert.NotEmpty(Include().Errors);
        Assert.Empty(Include(id).Errors);
    }

    [Fact]
    public async Task ANewVersion_KeepsTheBaseId_AndTheOldOneIsArchived()
    {
        var first = await Module("x = 1\n");
        var info = await Expect(200, _alice.GetAsync(Lib + "meta/beam.cpd"));

        await Expect(409, Put(_alice, "modules/beam.cpd", "x = 2\n"), "outdated");
        var second = await Submit("x = 2\n", basedOn: first);
        var third = await Submit("x = 3\n", basedOn: second);
        Assert.Contains("x = 1", Include().Lint);
        await Approve(third);

        var latest = await Expect(200, _alice.GetAsync(Lib + "meta/beam.cpd"));
        Assert.Equal(Text(info, "baseId"), Text(latest, "baseId"));
        Assert.Equal((third, 3), (Text(latest, "id"), latest.GetProperty("version").GetInt32()));
        Assert.Contains("x = 3", Include(Text(info, "baseId")).Lint);
        Assert.Contains("x = 1", Include(first).Lint);

        var waiting = Assert.Single((await Expect(200, _vera.GetAsync(Lib + "submissions"))).EnumerateArray());
        Assert.True(waiting.GetProperty("outdated").GetBoolean());
        await Expect(204, Mark(_vera, second, "testing"));
        await Expect(204, Mark(_bob, second, "vetting"));
        await Expect(409, Post(_s3.Admin, second, "approve"), "outdated");
        await Expect(403, Post(_bob, second, "reject"));
        await Expect(204, Post(_alice, second, "reject"));
        Assert.NotEmpty(Include(second).Errors);
    }

    [Fact]
    public async Task FilesOfAModule_AreProtectedToo()
    {
        await Expect(200, Put(_alice, "img/a.png", "one"));
        await Expect(200, Put(_alice, "data.csv", "1,2\n"));
        const string text = "'<img src=\"{s3:lib}/img/a.png\">\n#read M from {s3:lib}/data.csv\n";
        var stale = await Submit(text);
        await Expect(204, Mark(_vera, stale, "testing"));
        await Expect(204, Mark(_bob, stale, "vetting"));
        var image = Text(await Expect(200, _alice.GetAsync(Lib + "meta/img/a.png")), "id");
        await Expect(200, Put(_alice, "img/a.png", "two", ("If-Match", $"\"{image}\""), ("X-Calcpad-Replace", "true")));
        await Expect(409, Post(_s3.Admin, stale, "approve"), "files_changed");

        await Module(text, "fresh.cpd");

        foreach (var file in (string[])["img/a.png", "data.csv"])
        {
            var info = await Expect(200, _alice.GetAsync(Lib + "meta/" + file));
            Assert.Equal("module", Text(info, "type"));
            await Expect(409, Put(_alice, file, "x", ("If-Match", $"\"{Text(info, "id")}\""), ("X-Calcpad-Replace", "true")), "module");
            await Expect(409, _alice.DeleteAsync(Lib + "objects/" + file), "module");
        }
        await Tamper("img/a.png", "forged");
        Assert.Contains((await Expect(200, _alice.GetAsync(Lib + "changes"))).GetProperty("objects").EnumerateArray(),
            o => Text(o, "key") == "img/a.png" && o.GetProperty("altered").GetBoolean());
    }

    [Theory]
    [InlineData("'<img src=\"./none.png\">\n")]
    [InlineData("'<img src=\"./logo.png\">\n")]
    [InlineData("'<img src=\"{s3:other}/logo.png\">\n")]
    [InlineData("#include project.cpd\n")]
    [InlineData("#include ../../out.cpd\n")]
    [InlineData("#read M from C:/data.csv\n")]
    public async Task AModule_CantUseFilesOthersMightNotGet(string text)
    {
        await Expect(200, Put(_alice, "project.cpd", "y = 1\n"));
        await Expect(200, Put(_alice, "logo.png", "one"));
        await Expect(400, Put(_alice, "modules/beam.cpd", text));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AModuleChangedInGarage_IsAnErrorUntilItIsRestored(bool forged)
    {
        var id = await Module("x = 1\n");
        Assert.Empty(Include().Errors);
        var original = _s3.Store.Objects["beam.cpd"];
        var hash = S3ChangeList.Hash("x = 2\n"u8);

        // As someone who knows the metadata would
        await Tamper("beam.cpd", "x = 2\n", !forged ? [] : [.. original.Meta.Select(m => (m.Key, m.Key switch
        {
            "sha256" or "upload-sha256" => hash,
            "sha256-etag" => new FakeS3Store.Entry("x = 2\n"u8.ToArray(), []).ETag,
            _ => m.Value
        }))]);

        foreach (var reference in (string[])["beam.cpd", id, original.Meta["base-id"]])
        {
            var (html, lint, errors) = Include(reference);
            Assert.Contains("changed directly in storage", Assert.Single(errors));
            Assert.DoesNotContain("x = ", lint);
        }
        var staged = new ContentResolver().GetStagedContent("#include {s3:lib}/beam.cpd\n#read D from {s3:lib}/beam.cpd\n", Path.Combine(_root, "main.cpd"));
        Assert.Equal([0, 1], new CalcpadLinter().Lint(staged).Diagnostics.Where(d => d.Code == "CPD-1107").Select(d => d.Line));
        await Expect(409, _alice.GetAsync(Lib + "objects/beam.cpd"), "module_changed");
        await Expect(409, _alice.GetAsync($"{Lib}ids/{id}/content"), "module_changed");
        // The registered hash stays, also after a restart
        await _s3.RestartAsync();
        var entry = Assert.Single((await Expect(200, _alice.GetAsync(Lib + "changes"))).GetProperty("objects").EnumerateArray());
        Assert.True(entry.GetProperty("altered").GetBoolean());
        Assert.Equal(S3ChangeList.Hash(original.Body), Text(entry, "sha256"));
        Assert.Single(Include().Errors);

        _s3.Store.Objects["beam.cpd"] = original;
        await _alice.GetAsync(Lib + "meta/beam.cpd");
        Assert.Empty(Include().Errors);
    }

    [Fact]
    public async Task AChangedImageOrDataFile_IsAnErrorToo()
    {
        await Expect(200, Put(_alice, "a.png", "one"));
        await Expect(200, Put(_alice, "data.csv", "1,2\n"));
        await Module("'<img src=\"{s3:lib}/a.png\">\n#read M from {s3:lib}/data.csv\n");
        await Tamper("a.png", "two");
        await Tamper("data.csv", "3,4\n");
        _provider.Invalidate("lib");

        foreach (var (line, file) in (ValueTuple<string, string>[])[("#read M from {s3:lib}/data.csv\n", "data.csv"),
            ("'<img src=\"{s3:lib}/a.png\">\n", "a.png")])
        {
            var run = new CalcpadService().Convert(line, sourceFilePath: Path.Combine(_root, "main.cpd"));
            Assert.StartsWith($"{{s3:lib}}/{file} is a vetted module", Assert.Single(run.Errors).Message);
        }
    }

    [Fact]
    public async Task AModuleInAFolder_FindsItsFilesFromAnyWorksheet()
    {
        await Expect(200, Put(_alice, "steel/data.csv", "40,2\n"));
        await Module("p = 1\n", "steel/part.cpd");
        await Module("#include part.cpd\n#read D from {s3:lib}/steel/data.csv\ns = D.(1; 1) + D.(1; 2)\n", "steel/beam.cpd");

        var (html, _, errors) = Include("steel/beam.cpd");

        Assert.Empty(errors);
        Assert.Contains("42", html);
    }

    [Fact]
    public async Task ASubmissionChangedInGarage_CantBeApproved()
    {
        var id = await Submit("x = 1\n");
        await Expect(204, Mark(_vera, id, "testing"));
        await Expect(204, Mark(_bob, id, "vetting"));
        var key = Assert.Single(_s3.Store.Objects.Keys);
        _s3.Store.PutDirect(key, "x = 2\n");

        await Expect(409, Post(_s3.Admin, id, "approve"), "module_changed");
    }

    [Fact]
    public async Task AFileThatOnlyClaimsToBeAModule_IsRefused()
    {
        await Tamper("fake.cpd", "x = 1\n", ("type", "module"), ("id", Guid.NewGuid().ToString()),
            ("base-id", Guid.NewGuid().ToString()), ("version", "1"));
        await Expect(409, _alice.GetAsync(Lib + "objects/fake.cpd"), "module_changed");
    }

    [Fact]
    public async Task ACopyThatKeptItsIds_NeverStandsInForTheModule()
    {
        await Module("x = 1\n");
        var text = Encoding.UTF8.GetString(_s3.Store.Objects["beam.cpd"].Body);
        var baseId = _s3.Store.Objects["beam.cpd"].Meta["base-id"];
        foreach (var version in (string[])["2", "3"])
        {
            var info = await Expect(200, Put(_alice, "copy.cpd", text.Replace("x = 1", "x = " + version), version == "2" ? []
                : [("If-Match", $"\"{_s3.Store.Objects["copy.cpd"].Meta["id"]}\""), ("X-Calcpad-Replace", "true")]));
            Assert.Equal("project", Text(info, "type"));
        }

        Assert.Contains("x = 1", Include(baseId).Lint);
    }

    [Fact]
    public async Task AModuleDeletedInGarage_IsNotReplacedByAnUpload()
    {
        await Module("x = 1\n");
        _s3.Store.Objects.Clear();

        await Expect(409, Put(_alice, "beam.cpd", "x = 2\n"), "module_changed");
        await Expect(409, Put(_alice, "modules/beam.cpd", "x = 2\n"), "module_changed");
        await Expect(409, _alice.DeleteAsync(Lib + "objects/beam.cpd"), "module");
        await Expect(204, _s3.Admin.DeleteAsync(Lib + "objects/beam.cpd"));
        await Expect(200, Put(_alice, "beam.cpd", "x = 2\n"));
    }

    [Fact]
    public async Task AnApprovalThatWasCutShort_IsFinishedByTheNext()
    {
        var first = await Module("x = 1\n");
        var id = await Submit("x = 2\n", basedOn: first);
        await Expect(204, Mark(_vera, id, "testing"));
        await Expect(204, Mark(_bob, id, "vetting"));
        _s3.Store.FailPut = key => key == "beam.cpd";
        await Assert.ThrowsAsync<Xunit.Sdk.TrueException>(() => Expect(200, Post(_s3.Admin, id, "approve")));
        _s3.Store.FailPut = null;

        await Expect(200, Post(_s3.Admin, id, "approve"));

        Assert.Contains("x = 2", Include().Lint);
        Assert.Contains("x = 1", Include(first).Lint);
    }

    [Fact]
    public async Task ReplacingAFile_ArchivesTheOldOne()
    {
        var old = Text(await Expect(200, Put(_alice, "calc.cpd", "x = 1\n")), "id");
        var refused = await Expect(409, Put(_bob, "calc.cpd", "x = 2\n", ("If-None-Match", "*")), "exists");
        var current = Text(refused.GetProperty("current"), "id");
        Assert.Equal(old, current);

        var info = await Upload(new("lib", "calc.cpd", "x = 2\n", null, current));

        Assert.Equal(2, info.GetProperty("version").GetInt32());
        Assert.Contains("x = 1", Include(old).Lint);
        Assert.Contains("x = 2", Include("calc.cpd").Lint);
        await Expect(200, _bob.PutAsync(Lib + "locks/calc.cpd", null));
        Assert.Equal(423, Status(await Controller().Upload(new("lib", "calc.cpd", "x = 3\n", null, Text(info, "id")))));
        Assert.Equal(409, Status(await Controller().Upload(new("lib", "calc.cpd", "x = 3\n", null))));
    }

    [Fact]
    public async Task ASavedCopy_CanBeSubmittedAsTheNextVersion()
    {
        var id = await Module("x = 1\n");
        var path = Path.Combine(_root, "beam (2).cpd");

        Assert.IsType<OkObjectResult>(await Controller().Copy(new("lib", "beam.cpd", null, path)));
        Assert.Equal(409, Status(await Controller().Copy(new("lib", "beam.cpd", null, path))));
        Assert.Equal(400, Status(await Controller().Copy(new("lib", "beam.cpd", null, _provider.CacheRoot + "/lib/x.cpd"))));
        var text = File.ReadAllText(path);
        Assert.Contains(id, text);
        var info = await Upload(new("lib", "beam.cpd", text.Replace("x = 1", "x = 2"), path, Module: true));

        Assert.Equal(("submitted", 2), (Text(info, "state"), info.GetProperty("version").GetInt32()));
        Assert.IsType<OkObjectResult>(await Controller().Copy(new("lib", "beam.cpd", Guid.Parse(Text(info, "id")), path + ".cpd")));
        Assert.Contains("x = 2", File.ReadAllText(path + ".cpd"));
    }

    private static int Status(IActionResult result) => result switch
    {
        ObjectResult o => o.StatusCode ?? 200,
        ContentResult c => c.StatusCode!.Value,
        _ => throw new InvalidOperationException(result.ToString())
    };

    private async Task<JsonElement> Upload(S3Controller.UploadRequest request)
    {
        var result = await Controller().Upload(request);
        Assert.True(Status(result) == 200, (result as ContentResult)?.Content);
        // The local server passes on fewer fields
        var info = JsonSerializer.SerializeToElement(((ObjectResult)result).Value, JsonSerializerOptions.Web).GetProperty("info");
        return await Expect(200, _alice.GetAsync($"{Lib}ids/{Text(info, "id")}"));
    }

    [Fact]
    public async Task EachUser_HasABucketOfTheirOwn()
    {
        async Task<string[]> Names(HttpClient user) =>
            [.. (await Expect(200, user.GetAsync("api/buckets"))).EnumerateArray().Select(b => Text(b, "name"))];

        Assert.Equal(["lib", "user-vera"], await Names(_vera));
        Assert.Equal(["lib", "user-vera"], await Names(_vera));
        Assert.Equal(["lib", "user-alice"], await Names(_alice));

        var own = "api/buckets/user-vera/";
        var info = await Expect(200, _vera.PutAsync(own + "objects/a.cpd", new ByteArrayContent("a = 1\n"u8.ToArray())));
        Assert.Equal("user", Text(info, "type"));
        await Expect(400, _vera.PutAsync(own + "modules/b.cpd", new ByteArrayContent("a = 1\n"u8.ToArray())));
        await ExpectAsync(HttpStatusCode.Forbidden, _alice.GetAsync(own + "objects/a.cpd"));
        await Expect(200, _s3.Admin.GetAsync(own + "objects"));
        await Expect(400, _s3.Admin.PostAsJsonAsync("api/buckets", new { name = "mine", kind = "User" }));
    }

    [Fact]
    public async Task AnOlderDatabase_IsUpgraded()
    {
        using (var scope = _s3.App.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<S3ServerDbContext>().Database.ExecuteSqlRawAsync(
                """
                ALTER TABLE "Users" DROP COLUMN "IsQa";
                ALTER TABLE "Buckets" DROP COLUMN "OwnerId";
                DROP TABLE "ModuleReviews";
                DROP TABLE "ModuleVersions";
                """);

        await _s3.RestartAsync();

        await Expect(204, Mark(_vera, await Submit("x = 1\n"), "testing"));
        Assert.Contains("user-vera", await ExpectAsync(HttpStatusCode.OK, _vera.GetAsync("api/buckets")));
    }
}
