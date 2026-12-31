using Calcpad.Core;

namespace Calcpad.Tests;

[CollectionDefinition(nameof(RemoteProviderCollection), DisableParallelization = true)]
public class RemoteProviderCollection;

/// <summary>Extension-less GUID references and <c>{s3:bucket}</c> roots.</summary>
[Collection(nameof(RemoteProviderCollection))]
public sealed class FileReferenceTests : IDisposable
{
    private const string BaseId = "aaaaaaaa-0000-0000-0000-000000000000";
    private const string V1 = "11111111-0000-0000-0000-000000000000";
    private const string V2 = "22222222-0000-0000-0000-000000000000";

    private readonly string _root = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());

    public FileReferenceTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        FileReferences.RemoteProvider = null;
        Directory.Delete(_root, recursive: true);
    }

    private string Write(string relative, string content)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private static string Worksheet(string body, string id, int version) =>
        FileMetadata.WithFileInfo(body, new Dictionary<string, string>
        {
            [FileMetadata.BaseIdKey] = BaseId,
            [FileMetadata.IdKey] = id,
            [FileMetadata.VersionKey] = version.ToString()
        });

    private string Flatten(string source)
    {
        var macroParser = new MacroParser { Include = (f, _) => File.ReadAllText(f), SourceFilePath = Path.Combine(_root, "main.cpd") };
        macroParser.Parse(source, out var expanded, null, 0, false);
        return expanded;
    }

    [Fact]
    public void Include_ById_PicksThatExactVersion()
    {
        Write("lib/beam-v1.cpd", Worksheet("v = 1\n", V1, 1));
        Write("lib/beam-v2.cpd", Worksheet("v = 2\n", V2, 2));

        var expanded = Flatten($"#include ./lib/{V1}\n");

        Assert.Contains("v = 1", expanded);
        Assert.DoesNotContain("v = 2", expanded);
    }

    [Fact]
    public void Include_ByBaseId_PicksTheLatestVersion()
    {
        Write("lib/beam-v1.cpd", Worksheet("v = 1\n", V1, 1));
        Write("lib/beam-v2.cpd", Worksheet("v = 2\n", V2, 2));

        var expanded = Flatten($"#include ./lib/{BaseId}\n");

        Assert.Contains("v = 2", expanded);
        Assert.DoesNotContain("v = 1", expanded);
    }

    [Fact]
    public void Highlighter_ResolvesIncludeById()
    {
        Write("lib/beam.cpd", Worksheet("v = 7\n", V1, 1));

        var staged = new Calcpad.Highlighter.ContentResolution.ContentResolver()
            .GetStagedContent($"#include ./lib/{BaseId}\n", sourceFilePath: Path.Combine(_root, "main.cpd"));

        Assert.Contains("v = 7", string.Join('\n', staged.Stage2.Lines));
    }

    [Fact]
    public void Include_ByUnknownId_IsNotFound()
    {
        Write("lib/beam.cpd", Worksheet("v = 1\n", V1, 1));
        Assert.Contains("not found", Flatten($"#include ./lib/{Guid.NewGuid()}\n"), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void IsIdReference_RequiresAGuidWithoutExtension()
    {
        Assert.True(FileReferences.IsIdReference($"/a/{V1}", out _));
        Assert.False(FileReferences.IsIdReference($"/a/{V1}.cpd", out _));
        Assert.False(FileReferences.IsIdReference("/a/beam", out _));
    }

    [Fact]
    public void S3Token_WithoutAProvider_ReportsNotConnected()
    {
        Assert.False(new PathRoots().TryExpand("{s3:lib}/beam.cpd", out _, out var error));
        Assert.Contains("S3", error);
    }

    [Fact]
    public void S3Token_WithAnInvalidBucket_Fails()
    {
        FileReferences.RemoteProvider = new FakeProvider(Path.Combine(_root, "cache"));
        Assert.False(new PathRoots().TryExpand("{s3:Bad_Name}/beam.cpd", out _, out var error));
        Assert.Contains("S3", error);
    }

    [Fact]
    public void LibraryPath_OnS3_FetchesIncludesThroughTheProvider()
    {
        var provider = new FakeProvider(Path.Combine(_root, "cache"));
        provider.Objects["lib/steel/beam.cpd"] = "#include ./section.cpd\nb = 1\n";
        provider.Objects["lib/steel/section.cpd"] = "s = 2\n";
        FileReferences.RemoteProvider = provider;

        var expanded = Flatten("#LibraryPath {s3:lib}\n#include {library}/steel/beam.cpd\n");

        Assert.Contains("b = 1", expanded);
        Assert.Contains("s = 2", expanded);
    }

    [Fact]
    public void Include_ByIdOnS3_UsesTheProviderLookup()
    {
        var provider = new FakeProvider(Path.Combine(_root, "cache"));
        provider.Objects["lib/beam.cpd"] = "b = 1\n";
        provider.Ids[(Path.Combine(provider.CacheRoot, "lib"), Guid.Parse(V1))] = "lib/beam.cpd";
        FileReferences.RemoteProvider = provider;

        Assert.Contains("b = 1", Flatten($"#include {{s3:lib}}/{V1}\n"));
    }

    [Fact]
    public void Read_ByIdOnS3_TakesTheExtensionFromTheResolvedFile()
    {
        var provider = new FakeProvider(Path.Combine(_root, "cache"));
        provider.Objects["data/loads.csv"] = "1,2\n";
        provider.Ids[(Path.Combine(provider.CacheRoot, "data"), Guid.Parse(V1))] = "data/loads.csv";
        FileReferences.RemoteProvider = provider;

        var directive = ExpressionParser.EmbedReadDirective(
            $"#read M from {{s3:data}}/{V1}", Path.Combine(_root, "main.cpd"), new PathRoots(), out _);

        Assert.Equal("#read M from data:text/csv;base64,MSwyCg==", directive);
    }

    private string WriteCpdz(string relative, string content)
    {
        var path = Write(relative, "");
        File.WriteAllBytes(path, FileMetadata.EncodeText(content, path, null));
        return path;
    }

    private ExpressionParser Run(string source, bool write = true)
    {
        var parser = new ExpressionParser { SourceFilePath = Path.Combine(_root, "main.cpd"), AllowDataWrite = write, Debug = true };
        parser.Parse(source, true, false);
        return parser;
    }

    [Fact]
    public void ResolveLocalId_SkipsAFooterWithADuplicateKey()
    {
        Write("lib/bad.cpd", $"'<!--{{\"fileInfo\":{{\"id\":\"{V1}\",\"id\":\"{V1}\"}}}}-->\n");
        var good = Write("lib/good.cpd", Worksheet("v = 1\n", V2, 1));

        Assert.Equal(good, FileReferences.ResolveLocalId(Path.GetDirectoryName(good)!, Guid.Parse(V2)));
        Assert.Null(FileReferences.ResolveLocalId(Path.GetDirectoryName(good)!, Guid.Parse(V1)));
    }

    [Fact]
    public void ResolveLocalId_RetriesAFileThatCouldNotBeRead()
    {
        var path = Write("lib/beam.cpd", Worksheet("v = 1\n", V1, 1));
        var folder = Path.GetDirectoryName(path)!;
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Null(FileReferences.ResolveLocalId(folder, Guid.Parse(V1)));

        Assert.Equal(path, FileReferences.ResolveLocalId(folder, Guid.Parse(V1)));
    }

    [Theory]
    [InlineData("a.cpd", "b.cpd")]
    [InlineData("b.cpd", "a.cpd")]
    public void ResolveLocalId_PrefersTheHighestVersionThenTheFirstName(string first, string second)
    {
        foreach (var name in new[] { first, second })
        {
            Write("same/" + name, Worksheet("v = 1\n", V1, 1));
            Write("versions/" + name, Worksheet("v = 1\n", V1, name == "b.cpd" ? 2 : 1));
        }

        string Find(string folder, string id) =>
            Path.GetFileName(FileReferences.ResolveLocalId(Path.Combine(_root, folder), Guid.Parse(id)))!;

        Assert.Equal("a.cpd", Find("same", V1));
        Assert.Equal("a.cpd", Find("same", BaseId));
        Assert.Equal("b.cpd", Find("versions", V1));
        Assert.Equal("b.cpd", Find("versions", BaseId));
    }

    [Theory]
    [InlineData("./My Data/" + V1, "")]
    [InlineData("./My Data/" + V1, " type=R sep=','")]
    [InlineData("{s3:data}/" + V1, "@Sheet1!A1:B2")]
    [InlineData(V1, "!A1:B2")]
    [InlineData(V1, " SEP=';'")]
    public void TryGetDataPath_AnIdSourceRunsToItsOptions(string path, string options)
    {
        var line = $"#read M from {path}{options}";
        Assert.True(ExpressionParser.TryGetDataPath(line, out var start, out var length));
        Assert.Equal(path, line.Substring(start, length));
    }

    [Theory]
    [InlineData("exports/" + V1 + " results.csv", "")]
    [InlineData(V1 + " old/x.csv", " type=R")]
    [InlineData("./My Data/loads.csv", "@R1C1:R2C2")]
    [InlineData("loads.csv", " sep=','")]
    public void TryGetDataPath_AnOrdinaryPathIsNotTakenForAnId(string path, string options)
    {
        var line = $"#read M from {path}{options}";
        Assert.True(ExpressionParser.TryGetDataPath(line, out var start, out var length));
        Assert.Equal(path, line.Substring(start, length));
    }

    [Theory]
    [InlineData("./My Data/" + V1)]
    [InlineData("./" + V1 + " old/loads.csv")]
    [InlineData("./exports/" + V1 + " results.csv")]
    public void Read_FindsIdAndOrdinaryPathsWithSpaces(string source)
    {
        Write("My Data/table.cpd", Worksheet("1,2\n", V1, 1));
        Write(V1 + " old/loads.csv", "1,2\n");
        Write($"exports/{V1} results.csv", "1,2\n");

        Assert.Empty(Run($"#read M from {source}@R1C1:R1C2 type=R").Errors);
    }

    [Theory]
    [InlineData("#write", true)]
    [InlineData("#append", false)]
    public void Write_ToAnId_IsAnError(string keyword, bool write)
    {
        var path = Write("lib/beam.cpd", Worksheet("v = 1\n", V1, 1));
        var before = File.ReadAllText(path);

        var parser = Run($"M = [1; 2]\n{keyword} M to ./lib/{V1}\n", write);

        Assert.Contains("read-only", Assert.Single(parser.Errors).Message);
        Assert.Equal(before, File.ReadAllText(path));
    }

    [Theory]
    [InlineData("{s3:data}/out.csv")]
    [InlineData("{s3:data}/" + V1)]
    [InlineData("cache/data/out.csv")]
    public void Write_IntoTheS3Mirror_IsAnErrorAndFetchesNothing(string target)
    {
        var provider = new FakeProvider(Path.Combine(_root, "cache"));
        provider.Objects["data/out.csv"] = "1,2\n";
        provider.Ids[(Path.Combine(provider.CacheRoot, "data"), Guid.Parse(V1))] = "data/out.csv";
        FileReferences.RemoteProvider = provider;

        var parser = Run($"M = [1; 2]\n#write M to {target}\n");

        Assert.Contains("read-only", Assert.Single(parser.Errors).Message);
        Assert.False(File.Exists(Path.Combine(provider.CacheRoot, "data", "out.csv")));
    }

    [Fact]
    public void Highlighter_IncludesACompiledWorksheetById()
    {
        WriteCpdz("lib/beam.cpdz", Worksheet("v = 7\n", V1, 1));

        var staged = new Calcpad.Highlighter.ContentResolution.ContentResolver()
            .GetStagedContent($"#include ./lib/{V1}\n", sourceFilePath: Path.Combine(_root, "main.cpd"));

        Assert.Contains("v = 7", string.Join('\n', staged.Stage2.Lines));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Image_ById_ResolvesWithoutARootToken(bool absolute)
    {
        var path = Write("lib/pic.cpd", Worksheet("v = 1\n", V1, 1));
        var source = absolute ? Path.Combine(_root, "lib", V1) : $"./lib/{V1}";

        var html = Run($"'<img src=\"{source.Replace('\\', '/')}\">\n").HtmlResult;

        Assert.Contains($"src=\"{path.Replace('\\', '/')}\"", html);
    }

    [Fact]
    public void Image_OrdinaryAndUnknownIdPathsAreUnchanged()
    {
        var unknown = $"./lib/{Guid.NewGuid()}";
        var html = Run($"'<img src=\"./media/a.png\"><img src=\"{unknown}\">\n").HtmlResult;

        Assert.Contains("src=\"./media/a.png\"", html);
        Assert.Contains($"src=\"{unknown}\"", html);
    }

    internal sealed class FakeProvider(string cacheRoot) : IRemoteFileProvider
    {
        public Dictionary<string, string> Objects { get; } = [];
        public Dictionary<(string Folder, Guid Id), string> Ids { get; } = [];
        public HashSet<string> Altered { get; } = [];
        public string CacheRoot => cacheRoot;
        public bool IsAltered(string localPath) => Altered.Contains(localPath);
        public string MirrorPath(string fullPath) => null;
        public bool IsProtected(string fullPath) => false;
        public bool IsOutput(string fullPath) => false;
        public string WriteOutput(string fullPath, string worksheetPath, bool append, Action<string> write) => null;
        public string OwnOutput(string fullPath, string worksheetPath) => null;

        public bool TryEnsureLocal(string localPath)
        {
            var key = Path.GetRelativePath(cacheRoot, localPath).Replace('\\', '/');
            if (!Objects.TryGetValue(key, out var content))
                return false;
            Directory.CreateDirectory(Path.GetDirectoryName(localPath)!);
            File.WriteAllText(localPath, content);
            return true;
        }

        public string ResolveId(string folderPath, Guid id)
        {
            if (!Ids.TryGetValue((folderPath, id), out var key))
                return null;
            var path = Path.Combine(cacheRoot, key);
            return TryEnsureLocal(path) ? path : null;
        }
    }
}
