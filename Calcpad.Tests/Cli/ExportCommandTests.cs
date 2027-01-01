using Calcpad.Cli;
using Calcpad.Server.Services;

namespace Calcpad.Tests.Cli;

public sealed class ExportCommandTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("calcpad cli ").FullName;
    private readonly string _input;

    public ExportCommandTests()
    {
        _input = Path.Combine(_dir, "my beam.cpd");
        File.WriteAllText(_input, "a = 1");
    }

    public void Dispose() => Directory.Delete(_dir, true);

    [Theory]
    [InlineData("", "my beam.html")]
    [InlineData("pdf", "my beam.pdf")]
    [InlineData("DOCX", "my beam.docx")]
    public void Output_DefaultsToTheInputName(string format, string expected)
    {
        string[] args = format.Length == 0 ? [_input] : [_input, format];
        Assert.Equal(Path.Combine(_dir, expected), ExportCommand.Parse(args).Output);
    }

    [Fact]
    public void UnquotedPathWithSpaces_IsJoined()
    {
        var command = ExportCommand.Parse([.. _input.Split(' '), "html", "-s", "-b"]);
        Assert.Equal(_input, command.Input);
        Assert.True(command.IsSilent);
        Assert.True(command.IsBodyOnly);
    }

    [Theory]
    [InlineData("-b", ExportVariant.Report)]
    [InlineData("--preview", ExportVariant.Preview)]
    [InlineData("--input", ExportVariant.Input)]
    [InlineData("--unwrapped", ExportVariant.Unwrapped)]
    public void VariantFlag_SelectsTheVariant(string flag, ExportVariant expected) =>
        Assert.Equal(expected, ExportCommand.Parse([_input, flag]).Variant);

    [Theory]
    [InlineData("html", "--preview", "--input")]
    [InlineData("docx", "--input")]
    [InlineData("docx", "--unwrapped")]
    public void UnusableVariant_Throws(params string[] args) =>
        Assert.Throws<ArgumentException>(() => ExportCommand.Parse([_input, .. args]));

    [Fact]
    public void DirectoryOutput_GetsTheInputName() =>
        Assert.Equal(Path.Combine(_dir, "my beam.html"), ExportCommand.Parse([_input, _dir]).Output);

    [Theory]
    [InlineData("missing.cpd", "html")]
    [InlineData("beam.xyz", "html")]
    public void UnusableInput_Throws(string input, string output) =>
        Assert.Throws<ArgumentException>(() => ExportCommand.Parse([input, output]));

    [Fact]
    public void UnknownOutputFormat_Throws() =>
        Assert.Throws<ArgumentException>(() => ExportCommand.Parse([_input, "out.xyz"]));
}
