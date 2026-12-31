using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Calcpad.S3Server.Models;
using Calcpad.S3Server.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using S3Program = Calcpad.S3Server.Program;

namespace Calcpad.Tests;

/// <summary>The real S3 server on a loopback port, with the store faked and requests that can be made to fail.</summary>
internal sealed class S3LockApp : IAsyncDisposable
{
    public const string Password = "test-password";

    private readonly string _dir = Directory.CreateTempSubdirectory("calcpad-s3-locks").FullName;
    private string _url = "http://127.0.0.1:0";

    public FakeS3Store Store { get; } = new();
    public WebApplication App { get; private set; }
    public HttpClient Admin { get; private set; }

    /// <summary>A status to answer with before the request is handled, or null to go on.</summary>
    public Func<HttpRequest, int?> Fail { get; set; }
    /// <summary>Handles the request, then loses the answer.</summary>
    public Func<HttpRequest, bool> LoseReply { get; set; }

    public string Url => App.Urls.First() + "/";

    public static async Task<S3LockApp> StartAsync()
    {
        var app = new S3LockApp();
        await app.RunAsync();
        app.Admin = await app.LoginAsync("admin");
        await ExpectAsync(HttpStatusCode.Created, app.Admin.PostAsJsonAsync("api/buckets", new { name = "lib" }));
        return app;
    }

    private async Task RunAsync()
    {
        App = await S3Program.BuildAsync(
        [
            $"--contentRoot={_dir}",
            $"--urls={_url}",
            "--Logging:LogLevel:Default=Warning",
            "--Jwt:Secret=0123456789abcdef0123456789abcdef",
            $"--Data:Path={Path.Combine(_dir, "s3server.db")}",
            "--Admin:Username=admin",
            $"--Admin:Password={Password}"
        ], services =>
        {
            services.AddSingleton<IObjectStore>(Store);
            services.AddSingleton<IStartupFilter>(new Faults(this));
        });
        await App.StartAsync();
        _url = App.Urls.First();
    }

    public async Task RestartAsync()
    {
        await App.DisposeAsync();
        await RunAsync();
    }

    public async Task<HttpClient> LoginAsync(string username)
    {
        var client = new HttpClient { BaseAddress = new Uri(Url) };
        var response = await client.PostAsJsonAsync("api/auth/login", new { username, password = Password });
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", json.GetProperty("token").GetString());
        return client;
    }

    public async Task<(HttpClient Client, string Id)> AddUserAsync(string username, UserRole role = UserRole.Contributor)
    {
        var body = await ExpectAsync(HttpStatusCode.Created, Admin.PostAsJsonAsync("api/auth/register",
            new { username, email = $"{username}@localhost", password = Password, role = (int)role }));
        return (await LoginAsync(username), JsonDocument.Parse(body).RootElement.GetProperty("id").GetString());
    }

    public static async Task<string> ExpectAsync(HttpStatusCode expected, Task<HttpResponseMessage> request)
    {
        using var response = await request;
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"Expected {expected}, got {response.StatusCode}: {body}");
        return body;
    }

    public async ValueTask DisposeAsync()
    {
        await App.DisposeAsync();
        Directory.Delete(_dir, recursive: true);
    }

    private sealed class Faults(S3LockApp owner) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, inner) =>
            {
                if (owner.Fail?.Invoke(context.Request) is { } status)
                {
                    context.Response.StatusCode = status;
                    return;
                }
                if (owner.LoseReply?.Invoke(context.Request) != true)
                {
                    await inner();
                    return;
                }
                var body = context.Response.Body;
                context.Response.Body = new MemoryStream();
                await inner();
                context.Response.Body = body;
                context.Response.Headers.Clear();
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            });
            next(app);
        };
    }
}
