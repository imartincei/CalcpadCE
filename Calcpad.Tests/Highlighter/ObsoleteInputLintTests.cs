using System.Linq;
using Calcpad.Highlighter.Linter.Models;

namespace Calcpad.Tests.Highlighter
{
    public class ObsoleteInputLintTests(HighlighterLinterFixture fixture) : IClassFixture<HighlighterLinterFixture>
    {
        [Fact]
        public void EveryForm_IsAWarning()
        {
            var diagnostics = fixture.LintFile(System.IO.Path.Combine(fixture.ValidDir, "legacy_input.cpd")).Diagnostics;
            Assert.DoesNotContain(diagnostics, d => d.Severity == LinterSeverity.Error);
            Assert.Equal(["CPD-1103", "CPD-1103", "CPD-3419", "CPD-3420"],
                diagnostics.Where(d => d.Code is "CPD-1103" or "CPD-3419" or "CPD-3420").Select(d => d.Code).Order());
            Assert.All(diagnostics.Where(d => d.Code is "CPD-1103" or "CPD-3419" or "CPD-3420"),
                d => Assert.Equal(LinterSeverity.Warning, d.Severity));
        }
    }
}
