using System.Text;
using Calcpad.Core;
using Calcpad.S3Server.Models;
using Calcpad.S3Server.Services;

namespace Calcpad.Tests;

public class S3ServerTests
{
    private const string Bucket = "lib";

    private static readonly Caller Alice = new("1", "alice");
    private static readonly Caller Bob = new("2", "bob");

    private static byte[] Text(string s) => Encoding.UTF8.GetBytes(s);

    private static ObjectService Service(FakeS3Store store) => new(store, new FakeLockStore(), new FakeModuleStore());

    private static async Task<UploadResult> ReplaceAsync(ObjectService service, string key, byte[] body, Caller caller)
    {
        await service.LockAsync(Bucket, key, caller);
        return await service.UploadAsync(Bucket, key, body, null, caller);
    }

    private static async Task<byte[]> ReadAsync(ObjectService service, ObjectInfo info)
    {
        using var content = await service.OpenContentAsync(Bucket, info);
        using var bytes = new MemoryStream();
        await content!.Content.CopyToAsync(bytes);
        return bytes.ToArray();
    }

    [Fact]
    public async Task Upload_New_StampsFooterAndMetadata()
    {
        var store = new FakeS3Store();
        var service = Service(store);

        var result = await service.UploadAsync(Bucket, "steel/beam.cpd", Text("a = 1\n"), null, Alice);

        Assert.Equal(1, result.Info.Version);
        var info = FileMetadata.TryReadFileInfo(Encoding.UTF8.GetString(result.Content));
        Assert.Equal(result.Info.Id, FileMetadata.GetString(info, FileMetadata.IdKey));
        Assert.Equal(result.Info.BaseId, FileMetadata.GetString(info, FileMetadata.BaseIdKey));
        Assert.Equal("1", FileMetadata.GetString(info, FileMetadata.VersionKey));
        Assert.Equal("alice", FileMetadata.GetString(info, "lastUpdatedBy"));
        Assert.Equal(result.Info.Id, store.Objects["steel/beam.cpd"].Meta["id"]);
    }

    [Fact]
    public async Task Upload_KeepsALocalBaseIdOnFirstUpload()
    {
        var service = Service(new FakeS3Store());
        var baseId = Guid.NewGuid().ToString();
        var local = FileMetadata.WithFileInfo("a = 1\n", new Dictionary<string, string> { ["baseId"] = baseId, ["id"] = Guid.NewGuid().ToString() });

        var result = await service.UploadAsync(Bucket, "beam.cpd", Text(local), null, Alice);

        Assert.Equal(baseId, result.Info.BaseId);
    }

    [Fact]
    public async Task Upload_NextVersion_BumpsVersionChangesIdAndArchives()
    {
        var store = new FakeS3Store();
        var service = Service(store);
        var v1 = await service.UploadAsync(Bucket, "beam.cpd", Text("a = 1\n"), null, Alice);

        var edited = Encoding.UTF8.GetString(v1.Content).Replace("a = 1", "a = 2");
        var v2 = await ReplaceAsync(service, "beam.cpd", Text(edited), Bob);

        Assert.Equal(2, v2.Info.Version);
        Assert.Equal(v1.Info.BaseId, v2.Info.BaseId);
        Assert.NotEqual(v1.Info.Id, v2.Info.Id);
        Assert.True(store.Objects.ContainsKey(ObjectService.ArchiveKey("beam.cpd", v1.Info.Id!)));

        var pinned = await service.FindByIdAsync(Bucket, Guid.Parse(v1.Info.Id!), null);
        Assert.False(pinned!.Latest);
        Assert.Equal("beam.cpd", pinned.Key);
        Assert.Contains("a = 1", Encoding.UTF8.GetString(await ReadAsync(service, pinned)));

        var latest = await service.FindByIdAsync(Bucket, Guid.Parse(v1.Info.BaseId!), null);
        Assert.Equal(v2.Info.Id, latest!.Id);
    }

    [Fact]
    public async Task Upload_FromAStaleVersion_Conflicts()
    {
        var service = Service(new FakeS3Store());
        var v1 = await service.UploadAsync(Bucket, "beam.cpd", Text("a = 1\n"), null, Alice);
        var edited = Text(Encoding.UTF8.GetString(v1.Content).Replace("a = 1", "a = 2"));
        await ReplaceAsync(service, "beam.cpd", edited, Alice);

        await Assert.ThrowsAsync<UploadConflictException>(() => ReplaceAsync(service, "beam.cpd", v1.Content, Bob));
        await Assert.ThrowsAsync<UploadConflictException>(() =>
            service.UploadAsync(Bucket, "beam.cpd", v1.Content, "*", Bob));
    }

    [Fact]
    public async Task Upload_DataFile_StoresMetadataOnlyInS3()
    {
        var store = new FakeS3Store();
        var service = Service(store);

        var result = await service.UploadAsync(Bucket, "data/loads.csv", Text("1,2\n"), null, Alice);

        Assert.Equal("1,2\n", Encoding.UTF8.GetString(store.Objects["data/loads.csv"].Body));
        Assert.Equal(result.Info.BaseId, store.Objects["data/loads.csv"].Meta["base-id"]);
    }

    [Fact]
    public async Task List_ByPrefix_ReturnsLatestOnly()
    {
        var service = Service(new FakeS3Store());
        var v1 = await service.UploadAsync(Bucket, "steel/beam.cpd", Text("a = 1\n"), null, Alice);
        await ReplaceAsync(service, "steel/beam.cpd", Text(Encoding.UTF8.GetString(v1.Content).Replace("a = 1", "a = 2")), Alice);
        await service.UploadAsync(Bucket, "wood/joist.cpd", Text("a = 1\n"), null, Alice);

        var steel = await service.ListAsync(Bucket, "steel", includeVersions: false);
        Assert.Single(steel);
        Assert.Equal(2, (await service.ListAsync(Bucket, "steel", includeVersions: true)).Count);
    }

    [Fact]
    public async Task Delete_ArchivesTheLatestAndContinuesItsVersions()
    {
        var store = new FakeS3Store();
        var service = Service(store);
        var v1 = await service.UploadAsync(Bucket, "beam.cpd", Text("a = 1\n"), null, Alice);
        await service.ListAsync(Bucket, null, includeVersions: true);

        Assert.True(await service.DeleteAsync(Bucket, "beam.cpd", Alice));
        Assert.False(await service.DeleteAsync(Bucket, "beam.cpd", Alice));

        Assert.False(store.Objects.ContainsKey("beam.cpd"));
        var pinned = await service.FindByIdAsync(Bucket, Guid.Parse(v1.Info.Id!), null);
        Assert.False(pinned!.Latest);
        Assert.Equal(v1.Content, await ReadAsync(service, pinned));
        Assert.Null(await service.FindByIdAsync(Bucket, Guid.Parse(v1.Info.BaseId!), null));
        Assert.Empty(await service.ListAsync(Bucket, null, includeVersions: false));

        // A fresh service rebuilds the index from the store.
        var v2 = await Service(store).UploadAsync(Bucket, "beam.cpd", v1.Content, null, Alice);
        Assert.Equal(2, v2.Info.Version);
        Assert.Equal(v1.Info.BaseId, v2.Info.BaseId);
    }

    [Fact]
    public async Task Upload_ReplacesAFooterBaseIdThatIsNotAGuid()
    {
        var service = Service(new FakeS3Store());
        var local = FileMetadata.WithFileInfo("a = 1\n", new Dictionary<string, string> { ["baseId"] = "../x\r\ny" });

        var result = await service.UploadAsync(Bucket, "beam.cpd", Text(local), null, Alice);

        Assert.True(Guid.TryParse(result.Info.BaseId, out _));
    }

    [Theory]
    [InlineData("")]
    [InlineData("PK not a zip")]
    [InlineData("not deflate")]
    public async Task Upload_InvalidCpdz_Throws(string body)
    {
        var service = Service(new FakeS3Store());
        await Assert.ThrowsAsync<InvalidDataException>(() => service.UploadAsync(Bucket, "beam.cpdz", Text(body), null, Alice));
    }

    [Theory]
    [InlineData("../x.cpd")]
    [InlineData(".versions/x.cpd")]
    [InlineData(".versions")]
    [InlineData(".Versions/x.cpd")]
    [InlineData("a//b.cpd")]
    [InlineData("C:/x/y.cpd")]
    [InlineData("a/b:stream.cpd")]
    [InlineData("a\nb.cpd")]
    [InlineData("a\0.cpd")]
    [InlineData("a./b.cpd")]
    [InlineData(".. /b.cpd")]
    [InlineData("a*.cpd")]
    [InlineData("lib/CON.cpd")]
    [InlineData("com1")]
    [InlineData("a/6f9619ff-8b86-d011-b42d-00c04fc964ff")]
    [InlineData("a/6f9619ff-8b86-d011-b42d-00c04fc964ff.s3version")]
    [InlineData("a/6F9619FF-8B86-D011-B42D-00C04FC964FF.S3Version.cpd")]
    [InlineData("a/beam.cpd.download")]
    public void NormalizeKey_Rejects(string key) =>
        Assert.Throws<ArgumentException>(() => ObjectService.NormalizeKey(key));

    [Theory]
    [InlineData("/steel\\beam.cpd", "steel/beam.cpd")]
    [InlineData("a/.versions/x.cpd", "a/.versions/x.cpd")]
    [InlineData("console/common 1.cpd", "console/common 1.cpd")]
    [InlineData("a/6f9619ff-8b86-d011-b42d-00c04fc964ff.cpd", "a/6f9619ff-8b86-d011-b42d-00c04fc964ff.cpd")]
    [InlineData("cafe\u0301.cpd", "caf\u00e9.cpd")]
    public void NormalizeKey_Accepts(string key, string expected) =>
        Assert.Equal(expected, ObjectService.NormalizeKey(key));

    [Theory]
    [InlineData("Beam.cpd")]
    [InlineData("beam.cpd/x.cpd")]
    [InlineData("STEEL")]
    public async Task Upload_KeyThatCannotBeMirrored_Throws(string key)
    {
        var service = Service(new FakeS3Store());
        await service.UploadAsync(Bucket, "beam.cpd", Text("a = 1\n"), null, Alice);
        await service.UploadAsync(Bucket, "steel/x.cpd", Text("a = 1\n"), null, Alice);

        await Assert.ThrowsAsync<ArgumentException>(() => service.UploadAsync(Bucket, key, Text("a"), null, Alice));
    }

    [Theory]
    [InlineData(UserRole.Viewer, null, UserRole.Viewer)]
    [InlineData(UserRole.Viewer, UserRole.Contributor, UserRole.Contributor)]
    [InlineData(UserRole.Contributor, UserRole.Viewer, UserRole.Viewer)]
    [InlineData(UserRole.Contributor, UserRole.None, UserRole.None)]
    [InlineData(UserRole.Admin, UserRole.None, UserRole.Admin)]
    public void BucketAccess_GrantOverridesGlobalRoleExceptForAdmins(UserRole global, UserRole? grant, UserRole expected)
    {
        var bucketGrant = grant is { } role ? new BucketGrant { Role = role } : null;
        Assert.Equal(expected, BucketAccess.Resolve(new User { Role = global }, new Bucket(), bucketGrant));
    }
}
