using System.IO.Compression;
using Calcpad.Core;
using Calcpad.Server.Services;

namespace Calcpad.Tests;

/// <summary>Portable export and server reads of id, <c>{s3:}</c>, and compiled references.</summary>
[Collection(nameof(RemoteProviderCollection))]
public sealed class PortableReferenceTests : IDisposable
{
    private const string Id = "33333333-0000-0000-0000-000000000000";

    private readonly string _root = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());

    public PortableReferenceTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        FileReferences.RemoteProvider = null;
        Directory.Delete(_root, recursive: true);
    }

    private string At(string relative) => Path.Combine(_root, relative);

    private string Write(string relative, string content)
    {
        var path = At(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, FileMetadata.EncodeText(content, path, null));
        return path;
    }

    private static string Worksheet(string body) =>
        FileMetadata.WithFileInfo(body, new Dictionary<string, string> { [FileMetadata.IdKey] = Id });

    private FileReferenceTests.FakeProvider Remote()
    {
        var provider = new FileReferenceTests.FakeProvider(At("cache"));
        FileReferences.RemoteProvider = provider;
        return provider;
    }

    /// <summary>Packs, unpacks, and returns the folder.</summary>
    private string Unpack(string content)
    {
        var result = PortablePackage.Build(content, At("root.cpd"));
        Assert.Empty(result.Errors);
        var target = At("unpacked");
        new ZipArchive(new MemoryStream(result.Zip!)).ExtractToDirectory(target);
        return target;
    }

    private static string Expand(string folder)
    {
        var path = Path.Combine(folder, "root.cpd");
        var parser = new MacroParser { Include = (f, _) => FileMetadata.ReadText(f), SourceFilePath = path };
        parser.Parse(File.ReadAllText(path), out var expanded, null, 0, false);
        Assert.Empty(parser.Errors);
        return expanded;
    }

    [Theory]
    [InlineData("lib/beam.cpd")]
    [InlineData("lib/beam.cpdz")]
    public void Package_BundlesAnIncludeById(string name)
    {
        Write(name, Worksheet("v = 7\n"));

        var unpacked = Unpack($"#include ./lib/{Id}\n");

        Assert.Contains("v = 7", Expand(unpacked));
        Assert.Contains($"root.cpd.refs/{Path.GetFileName(name)}", File.ReadAllText(Path.Combine(unpacked, "root.cpd")));
    }

    [Theory]
    [InlineData("#LibraryPath")]
    [InlineData("#ProjectPath")]
    public void Package_OpensSignedOut_WithoutItsS3Root(string keyword)
    {
        var token = keyword == "#LibraryPath" ? "{library}" : "{project}";
        var provider = Remote();
        provider.Objects["lib/beam.cpd"] = $"{keyword} {{s3:lib}} 'shared\n#include {token}/b.cpd\n";
        provider.Objects["lib/b.cpd"] = "v = 7\n";

        var unpacked = Unpack($"{keyword} {{s3:lib}}\n#include {token}/beam.cpd\n");

        FileReferences.RemoteProvider = null;
        Assert.Contains("v = 7", Expand(unpacked));
        var root = File.ReadAllText(Path.Combine(unpacked, "root.cpd"));
        Assert.StartsWith($"{keyword} .\n#include root.cpd.refs/", root);
        Assert.StartsWith($"{keyword} .. 'shared\n", File.ReadAllText(Path.Combine(unpacked, "root.cpd.refs", "beam.cpd")));
    }

    [Fact]
    public void Package_IgnoresARootNamedInAComment()
    {
        var provider = Remote();
        provider.Objects["lib/b.cpd"] = "v = 7\n";

        var unpacked = Unpack("#LibraryPath {s3:lib}\n'Uses {library}\n\"And {library}\n#include {library}/b.cpd\n");

        Assert.StartsWith("#LibraryPath .\n", File.ReadAllText(Path.Combine(unpacked, "root.cpd")));
    }

    [Fact]
    public void Package_KeepsALocalRootAsWritten()
    {
        Write("shared/b.cpd", "v = 7\n");

        var unpacked = Unpack("#LibraryPath ./shared\n#include {library}/b.cpd\n");

        Assert.StartsWith("#LibraryPath ./shared\n", File.ReadAllText(Path.Combine(unpacked, "root.cpd")));
    }

    [Fact]
    public void Package_FetchesS3References()
    {
        var provider = Remote();
        provider.Objects["lib/beam.cpd"] = "v = 7\n";
        provider.Objects["lib/loads.csv"] = "1,2\n";
        provider.Ids[(Path.Combine(provider.CacheRoot, "lib"), Guid.Parse(Id))] = "lib/loads.csv";

        var unpacked = Unpack($"#include {{s3:lib}}/beam.cpd\n#read M from {{s3:lib}}/{Id} type=R\n");

        Assert.Contains("v = 7", Expand(unpacked));
        Assert.Contains("#read M from root.cpd.refs/loads.csv type=R",
            File.ReadAllText(Path.Combine(unpacked, "root.cpd")));
    }

    [Fact]
    public void Compile_ResolvesImageTokensAndIds()
    {
        var provider = Remote();
        provider.Objects["lib/logo.png"] = "png";
        var sheet = Write("media/pic.cpd", Worksheet("v = 1\n"));

        var result = PortableWorksheet.Build(
            $"'<img src=\"{{s3:lib}}/logo.png\">\n'<img src=\"./media/{Id}\">\n", At("root.cpd"));

        Assert.Empty(result.Errors);
        Assert.True(File.Exists(Path.Combine(provider.CacheRoot, "lib", "logo.png")));
        Assert.Contains(sheet.Replace('\\', '/'), result.Content);
    }

    [Theory]
    [InlineData("./lib/" + Id)]
    [InlineData("{s3:lib}/out.csv")]
    public void Export_RefusesAReadOnlyOutputTarget(string target)
    {
        Remote();
        Write("lib/beam.cpd", Worksheet("v = 1\n"));
        var content = $"M = [1; 2]\n#write M to {target}\n";

        Assert.Contains("read-only", Assert.Single(PortableWorksheet.Build(content, At("root.cpd")).Errors));
        Assert.Contains("read-only", Assert.Single(PortablePackage.Build(content, At("root.cpd")).Errors));
    }

    [Fact]
    public void ServerInclude_DecodesACompiledWorksheet()
    {
        var path = Write("beam.cpdz", "v = 7\n");

        Assert.Contains("v = 7", CalcpadService.CreateIncludeDelegate()(path, new()));
    }
}
