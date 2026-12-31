using System.Text;
using System.Text.Json;
using Calcpad.Server.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Calcpad.Tests;

[Collection(nameof(RemoteProviderCollection))]
public sealed class S3RemoteControllerTests : IDisposable
{
    private readonly S3Fixture _s3 = new();

    public void Dispose() => _s3.Dispose();

    private S3Controller Controller(string method = "GET", byte[] body = null)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Response.Body = new MemoryStream();
        if (body is not null)
        {
            context.Request.Body = new MemoryStream(body);
            context.Request.ContentLength = body.Length;
            context.Request.ContentType = "application/octet-stream";
        }
        return new S3Controller(_s3.Session, _s3.Provider) { ControllerContext = new() { HttpContext = context } };
    }

    private static int? Status(IActionResult result) => result switch
    {
        ObjectResult o => o.StatusCode,
        ContentResult c => c.StatusCode,
        _ => null
    };

    [Theory]
    [InlineData("a#b.cpd", "a%23b.cpd")]
    [InlineData("a?b.cpd", "a%3Fb.cpd")]
    [InlineData("a%20b.cpd", "a%2520b.cpd")]
    [InlineData("my folder/a b.cpd", "my%20folder/a%20b.cpd")]
    public async Task Relay_EscapesEachSegment(string key, string expected)
    {
        _s3.Server.Handle = _ => new(204);

        await Controller("DELETE").Remote("buckets/lib/objects/" + key);

        Assert.Equal("/api/buckets/lib/objects/" + expected, Assert.Single(_s3.Server.Requests).RawUrl);
    }

    [Theory]
    [InlineData("../secret")]
    [InlineData("buckets/lib/../../../secret")]
    [InlineData("buckets\\..\\..\\secret")]
    public async Task Relay_RejectsDotSegments(string path)
    {
        Assert.Equal(400, Status(await Controller().Remote(path)));
        Assert.Empty(_s3.Server.Requests);
    }

    [Fact]
    public async Task Relay_PassesBytesAndHeadersBothWays()
    {
        byte[] sent = [0, 255, 128, 195, 40, 13, 10], received = [255, 254, 0, 200, 1];
        _s3.Server.Handle = _ =>
        {
            var reply = new FakeResponse(200, received);
            reply.Headers["ETag"] = "\"v2\"";
            reply.Headers["X-Calcpad-Id"] = "v2";
            return reply;
        };
        var controller = Controller("PUT", sent);
        controller.Request.Headers.IfMatch = "\"v1\"";
        controller.Request.Headers.IfNoneMatch = "\"v0\"";
        controller.Request.QueryString = new QueryString("?prefix=a%20b");

        await controller.Remote("buckets/lib/objects/a.png");

        var request = Assert.Single(_s3.Server.Requests);
        Assert.Equal(sent, request.Body);
        Assert.Equal("\"v1\"", request.Headers["If-Match"]);
        Assert.Equal("\"v0\"", request.Headers["If-None-Match"]);
        Assert.Equal("Bearer token-alice", request.Headers["Authorization"]);
        Assert.EndsWith("?prefix=a%20b", request.RawUrl);
        Assert.Equal(received, ((MemoryStream)controller.Response.Body).ToArray());
        Assert.Equal("\"v2\"", controller.Response.Headers.ETag.ToString());
        Assert.Equal("v2", controller.Response.Headers["X-Calcpad-Id"].ToString());
    }

    [Fact]
    public async Task Relay_UnauthorizedSignsOut()
    {
        _s3.Status = 401;
        var controller = Controller();

        await controller.Remote("buckets");

        Assert.Equal(401, controller.Response.StatusCode);
        Assert.False(_s3.Session.IsConnected);
    }

    [Theory]
    [InlineData(403)]
    [InlineData(404)]
    public async Task Relay_DeniedChangesDropTheBucketsCopies(int status)
    {
        _s3.Put("lib/beam.cpd", "b = 1");
        _s3.Put("job/kept.cpd", "d = 1");
        Assert.True(_s3.Refetch("lib/beam.cpd"));
        Assert.True(_s3.Refetch("job/kept.cpd"));

        _s3.Status = status;
        await Controller().Remote("buckets/lib/changes");
        _s3.Status = 500;

        Assert.False(_s3.Refetch("lib/beam.cpd"));
        Assert.True(_s3.Refetch("job/kept.cpd"));
    }

    [Fact]
    public async Task Relay_UnreachableIsBadGateway()
    {
        _s3.Server.Dispose();
        Assert.Equal(502, Status(await Controller().Remote("buckets")));
    }

    [Fact]
    public async Task Upload_UnauthorizedSignsOut()
    {
        _s3.Status = 401;

        var result = await Controller().Upload(new("lib", "a.cpd", "a = 1", null));

        Assert.Equal(401, Status(result));
        Assert.False(_s3.Session.IsConnected);
    }

    [Fact]
    public async Task Upload_ReturnsOnlyTheVersionInfo()
    {
        _s3.Server.Handle = _ => new(200, Encoding.UTF8.GetBytes(
            """{"key":"a.cpd","latest":true,"id":"v1","baseId":"b1","version":1}"""))
        { ContentType = "application/json" };

        var result = await Controller().Upload(new("lib", "a.cpd", "a = 1", null));

        var reply = JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(result).Value);
        Assert.Equal("info", Assert.Single(reply.EnumerateObject()).Name);
    }

    [Theory]
    [InlineData("..", "a.cpd")]
    [InlineData("lib/../x", "a.cpd")]
    [InlineData("lib", "../a.cpd")]
    [InlineData("lib", "")]
    public async Task Upload_RejectsBadTargets(string bucket, string key)
    {
        Assert.Equal(400, Status(await Controller().Upload(new(bucket, key, "a = 1", null))));
        Assert.Empty(_s3.Server.Requests);
    }

    [Theory]
    [InlineData("<html></html>")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"token":"t","user":{}}""")]
    [InlineData("""{"token":"t","user":{},"serverId":""}""")]
    public async Task SignIn_AgainstAnotherKindOfServerIsBadGateway(string body)
    {
        _s3.Server.Handle = _ => new(200, Encoding.UTF8.GetBytes(body)) { ContentType = "text/html" };

        var result = await Controller().StartSession(new(_s3.Server.Url.ToString(), "u", "p"));

        Assert.Equal(502, Status(result));
    }

    [Fact]
    public async Task SignIn_UnreachableIsBadGateway()
    {
        _s3.Server.Dispose();
        Assert.Equal(502, Status(await Controller().StartSession(new(_s3.Server.Url.ToString(), "u", "p"))));
    }

    [Fact]
    public void RequestLimits_MatchTheS3Server()
    {
        var server = Limit(typeof(Calcpad.S3Server.Controllers.ObjectsController), "Put");

        Assert.Equal(server, Limit(typeof(S3Controller), nameof(S3Controller.Remote)));
        // JSON escaping can double an upload body
        Assert.Equal(2 * server + 1024 * 1024, Limit(typeof(S3Controller), nameof(S3Controller.Upload)));
    }

    private static long Limit(Type controller, string action) =>
        (long)controller.GetMethod(action)!.GetCustomAttributesData()
            .Single(a => a.AttributeType == typeof(RequestSizeLimitAttribute))
            .ConstructorArguments[0].Value!;
}
