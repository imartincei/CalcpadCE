using Calcpad.Highlighter.ContentResolution;
using Calcpad.Highlighter.Linter.Models;

namespace Calcpad.Tests.Highlighter
{
    public class StringFunctionTypeTests
    {
        private static CalcpadType TypeOf(string content, string name) =>
            new ContentResolver().GetStagedContent(content).Stage3.TypeTracker.GetVariableInfo(name).Type;

        [Theory]
        [InlineData("n = len$(t$)")]
        [InlineData("n = val$(t$)")]
        [InlineData("n = compare$(t$; 'a')")]
        [InlineData("n = instr$(t$; 'a')")]
        [InlineData("n = find$(t$; 'a')")]
        public void NumberReturningStringFunction_IsValue(string line)
        {
            Assert.Equal(CalcpadType.Value, TypeOf($"t$ = 'abc'\n{line}\n", "n"));
        }
    }
}
