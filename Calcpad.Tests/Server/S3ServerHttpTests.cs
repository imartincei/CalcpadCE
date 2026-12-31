using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using S3Program = Calcpad.S3Server.Program;
using Calcpad.S3Server.Models;
using Calcpad.S3Server.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace Calcpad.Tests;

/// <summary>The real app on a loopback port, with the S3 store faked.</summary>
public sealed class S3ServerHttpTests : IAsyncLifetime
{
    private const string Password = "test-password";
    private const string Secret = "0123456789abcdef0123456789abcdef";

    private readonly string _dir = Directory.CreateTempSubdirectory("calcpad-s3-test").FullName;
    private readonly FakeS3Store _store = new();
    private WebApplication _app = null!;
    private HttpClient _admin = null!;
    private string _adminId = string.Empty;

    public async Task InitializeAsync()
    {
        _app = await S3Program.BuildAsync(Args(Secret), s => s.AddSingleton<IObjectStore>(_store));
        await _app.StartAsync();
        (_admin, _adminId) = await LoginAsync("admin");
        await ExpectAsync(HttpStatusCode.Created, _admin.PostAsJsonAsync("api/buckets", new { name = "lib" }));
    }

    public async Task DisposeAsync()
    {
        await _app.DisposeAsync();
        Directory.Delete(_dir, recursive: true);
    }

    private string[] Args(string secret) =>
    [
        $"--contentRoot={_dir}",
        "--urls=http://127.0.0.1:0",
        "--Logging:LogLevel:Default=Warning",
        $"--Jwt:Secret={secret}",
        $"--Data:Path={Path.Combine(_dir, "s3server.db")}",
        "--Admin:Username=admin",
        $"--Admin:Password={Password}"
    ];

    private HttpClient Client() => new() { BaseAddress = new Uri(_app.Urls.First()) };

    private async Task<(HttpClient, string Id)> LoginAsync(string username)
    {
        var client = Client();
        var response = await client.PostAsJsonAsync("api/auth/login", new { username, password = Password });
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", json.GetProperty("token").GetString());
        return (client, json.GetProperty("user").GetProperty("id").GetString()!);
    }

    private async Task<(HttpClient, string Id)> AddUserAsync(string username, UserRole role)
    {
        await ExpectAsync(HttpStatusCode.Created, _admin.PostAsJsonAsync("api/auth/register",
            new { username, email = $"{username}@localhost", password = Password, role = (int)role }));
        return await LoginAsync(username);
    }

    private static async Task<string> ExpectAsync(HttpStatusCode expected, Task<HttpResponseMessage> request)
    {
        using var response = await request;
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"Expected {expected}, got {response.StatusCode}: {body}");
        return body;
    }

    private static Task<HttpResponseMessage> PutAsync(HttpClient client, string key, string body) =>
        client.PutAsync($"api/buckets/lib/objects/{key}", new ByteArrayContent(Encoding.UTF8.GetBytes(body)));

    private Task<HttpResponseMessage> SetGrantAsync(string userId, UserRole role) =>
        _admin.PutAsJsonAsync("api/buckets/lib/grants", new { userId, role = (int)role });

    [Fact]
    public async Task Grants_OverrideTheGlobalRole()
    {
        var (viewer, viewerId) = await AddUserAsync("vera", UserRole.Viewer);

        await ExpectAsync(HttpStatusCode.Unauthorized, Client().GetAsync("api/buckets"));
        await ExpectAsync(HttpStatusCode.Forbidden, PutAsync(viewer, "a.cpd", "a = 1\n"));
        await ExpectAsync(HttpStatusCode.Forbidden, viewer.PostAsJsonAsync("api/buckets", new { name = "other" }));
        await ExpectAsync(HttpStatusCode.Forbidden, viewer.PutAsJsonAsync("api/buckets/lib/grants",
            new { userId = viewerId, role = (int)UserRole.Admin }));

        await ExpectAsync(HttpStatusCode.NoContent, SetGrantAsync(viewerId, UserRole.Contributor));
        await ExpectAsync(HttpStatusCode.OK, PutAsync(viewer, "a.cpd", "a = 1\n"));

        await ExpectAsync(HttpStatusCode.NoContent, SetGrantAsync(viewerId, UserRole.None));
        await ExpectAsync(HttpStatusCode.Forbidden, viewer.GetAsync("api/buckets/lib/objects/a.cpd"));
        Assert.DoesNotContain("\"lib\"", await ExpectAsync(HttpStatusCode.OK, viewer.GetAsync("api/buckets")));
    }

    [Fact]
    public async Task ADemotedAdmin_LosesAdminRightsAtOnce()
    {
        var (other, otherId) = await AddUserAsync("olga", UserRole.Admin);
        await ExpectAsync(HttpStatusCode.OK, other.GetAsync("api/users"));

        await ExpectAsync(HttpStatusCode.OK, _admin.PutAsJsonAsync($"api/users/{otherId}", new { role = (int)UserRole.Viewer }));

        await ExpectAsync(HttpStatusCode.Forbidden, other.GetAsync("api/users"));
        await ExpectAsync(HttpStatusCode.Forbidden, other.DeleteAsync("api/buckets/lib"));
        await ExpectAsync(HttpStatusCode.OK, other.GetAsync("api/auth/profile"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADeactivatedOrDeletedUser_IsRefused(bool delete)
    {
        var (other, otherId) = await AddUserAsync("olga", UserRole.Admin);

        await ExpectAsync(delete ? HttpStatusCode.NoContent : HttpStatusCode.OK, delete
            ? _admin.DeleteAsync($"api/users/{otherId}")
            : _admin.PutAsJsonAsync($"api/users/{otherId}", new { isActive = false }));

        foreach (var route in new[] { "api/auth/profile", "api/users", "api/buckets", "api/buckets/lib/objects" })
            await ExpectAsync(HttpStatusCode.Unauthorized, other.GetAsync(route));
    }

    [Fact]
    public async Task TheLastActiveAdmin_CannotBeRemoved()
    {
        var url = $"api/users/{_adminId}";
        await ExpectAsync(HttpStatusCode.Conflict, _admin.PutAsJsonAsync(url, new { role = (int)UserRole.Viewer }));
        await ExpectAsync(HttpStatusCode.Conflict, _admin.PutAsJsonAsync(url, new { isActive = false }));
        await ExpectAsync(HttpStatusCode.BadRequest, _admin.DeleteAsync(url));
        using (var scope = _app.Services.CreateScope())
            Assert.Equal(UserChange.LastAdmin, await scope.ServiceProvider.GetRequiredService<AuthService>().DeleteUserAsync(_adminId));

        // An inactive admin does not count.
        var (_, otherId) = await AddUserAsync("olga", UserRole.Admin);
        await ExpectAsync(HttpStatusCode.OK, _admin.PutAsJsonAsync($"api/users/{otherId}", new { isActive = false }));
        await ExpectAsync(HttpStatusCode.Conflict, _admin.PutAsJsonAsync(url, new { isActive = false }));

        await ExpectAsync(HttpStatusCode.OK, _admin.PutAsJsonAsync($"api/users/{otherId}", new { isActive = true }));
        await ExpectAsync(HttpStatusCode.OK, _admin.PutAsJsonAsync(url, new { role = (int)UserRole.Viewer }));
    }

    [Fact]
    public async Task Upload_WithAFormContentType_KeepsTheBody()
    {
        var body = new StringContent("a = 1\n", Encoding.UTF8, "application/x-www-form-urlencoded");

        await ExpectAsync(HttpStatusCode.OK, _admin.PutAsync("api/buckets/lib/objects/a.cpd", body));

        Assert.StartsWith("a = 1\n", Encoding.UTF8.GetString(_store.Objects["a.cpd"].Body));
    }

    [Fact]
    public async Task Upload_BadInput_Returns400()
    {
        await ExpectAsync(HttpStatusCode.BadRequest, PutAsync(_admin, "a.cpdz", "PK not a zip"));
        await ExpectAsync(HttpStatusCode.BadRequest, PutAsync(_admin, "C%3A/x.cpd", "a = 1\n"));
    }

    [Fact]
    public async Task DeletingABucket_CountsArchivesAndForgetsItsIndex()
    {
        await ExpectAsync(HttpStatusCode.OK, PutAsync(_admin, "a.cpd", "a = 1\n"));
        await ExpectAsync(HttpStatusCode.OK, _admin.GetAsync("api/buckets/lib/objects"));
        await ExpectAsync(HttpStatusCode.NoContent, _admin.DeleteAsync("api/buckets/lib/objects/a.cpd"));

        var error = await ExpectAsync(HttpStatusCode.Conflict, _admin.DeleteAsync("api/buckets/lib"));
        Assert.Contains("Archived versions", error);

        _store.Objects.Clear();
        await ExpectAsync(HttpStatusCode.NoContent, _admin.DeleteAsync("api/buckets/lib"));
        await ExpectAsync(HttpStatusCode.Created, _admin.PostAsJsonAsync("api/buckets", new { name = "lib" }));
        Assert.Equal("[]", await ExpectAsync(HttpStatusCode.OK, _admin.GetAsync("api/buckets/lib/objects?versions=true")));
    }

    [Fact]
    public async Task Changes_HaveAnETag_AndContentHasItsHash()
    {
        await ExpectAsync(HttpStatusCode.OK, PutAsync(_admin, "a.cpd", "a = 1\n"));
        using var first = await _admin.GetAsync("api/buckets/lib/changes");
        var etag = first.Headers.ETag!;
        var body = await first.Content.ReadFromJsonAsync<JsonElement>();
        var entry = Assert.Single(body.GetProperty("objects").EnumerateArray());
        Assert.Equal($"\"{body.GetProperty("revision").GetString()}\"", etag.Tag);
        Assert.Equal(["altered", "baseId", "id", "key", "latest", "lockedAt", "lockedBy", "sha256", "state", "type", "version"],
            entry.EnumerateObject().Select(p => p.Name).Order());

        async Task<HttpStatusCode> Again()
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "api/buckets/lib/changes");
            request.Headers.IfNoneMatch.Add(etag);
            using var response = await _admin.SendAsync(request);
            return response.StatusCode;
        }
        Assert.Equal(HttpStatusCode.NotModified, await Again());

        using var content = await _admin.GetAsync("api/buckets/lib/objects/a.cpd");
        Assert.Equal(entry.GetProperty("sha256").GetString(), content.Headers.GetValues("X-Calcpad-Sha256").Single());
        Assert.Equal(_store.Objects["a.cpd"].Body, await content.Content.ReadAsByteArrayAsync());
        Assert.Equal(_store.Objects["a.cpd"].Body.Length, content.Content.Headers.ContentLength);

        await ExpectAsync(HttpStatusCode.NoContent, _admin.DeleteAsync("api/buckets/lib/objects/a.cpd"));
        Assert.Equal(HttpStatusCode.OK, await Again());

        var (viewer, viewerId) = await AddUserAsync("vera", UserRole.Viewer);
        await ExpectAsync(HttpStatusCode.OK, viewer.GetAsync("api/buckets/lib/changes"));
        await ExpectAsync(HttpStatusCode.NoContent, SetGrantAsync(viewerId, UserRole.None));
        await ExpectAsync(HttpStatusCode.Forbidden, viewer.GetAsync("api/buckets/lib/changes"));
    }

    [Fact]
    public async Task Dates_AreUtc()
    {
        async Task<JsonElement> Get(string url) => await _admin.GetFromJsonAsync<JsonElement>(url);

        Assert.EndsWith("Z", (await Get("api/buckets"))[0].GetProperty("createdAt").GetString());
        var user = (await Get("api/users"))[0];
        Assert.EndsWith("Z", user.GetProperty("createdAt").GetString());
        Assert.EndsWith("Z", user.GetProperty("lastLoginAt").GetString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("too-short")]
    [InlineData("replace-with-at-least-32-random-characters")]
    public async Task Startup_RejectsAWeakOrPlaceholderSecret(string secret) =>
        await Assert.ThrowsAsync<InvalidOperationException>(() => S3Program.BuildAsync(Args(secret)));

    [Fact]
    public void EnvExample_ShipsNoSecrets()
    {
        var lines = File.ReadAllLines(Path.Combine(RepoRoot(), "Calcpad.Web", "s3-server", ".env.example"));
        foreach (var name in new[] { "GARAGE_RPC_SECRET", "GARAGE_ADMIN_TOKEN", "JWT_SECRET", "ADMIN_PASSWORD" })
            Assert.Contains($"{name}=", lines);
    }

    private static string RepoRoot([CallerFilePath] string file = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));
}
