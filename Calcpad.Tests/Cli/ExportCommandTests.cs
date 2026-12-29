using Calcpad.Cli;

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
