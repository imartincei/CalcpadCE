using Markdig;
using Markdig.Renderers;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Calcpad.Core
{
    public partial class ExpressionParser
    {
        private enum ParseMode { Cpd, Html, Markdown }

        private static readonly MarkdownPipeline MarkdownModePipeline = new MarkdownPipelineBuilder()
            .UseEmphasisExtras()
            .UseListExtras()
            .UsePipeTables()
            .UseTaskLists()
            .UseAutoLinks()
            .Build();

        private ParseMode _parseMode;
        private bool _modeSuppressed;
        private readonly Stack<(ParseMode, bool)> _parseModeStack = new();
        private readonly StringBuilder _mdBuffer = new();
        private readonly List<(int Line, int SourceLine)> _mdLines = new();

        // What the string values of the buffered lines add to them
        private long _mdValueChars;

        private bool IsNonCpdMode => _parseMode != ParseMode.Cpd;

        // Markdig is super-linear on pathological input, so a block is capped by size as well as by line count.
        private const int MaxMarkdownChars = 4_000_000;

        private void ParseNonCpdModeLine(ReadOnlySpan<char> line)
        {
            if (!_isVisible || _htmlLines >= MaxHtmlLines)
                return;

            if (StringsActive && _calculate && !_isCheck && line.Contains('$'))
                line = ExpandText(line.ToString(), false);

            if (++_htmlLines == MaxHtmlLines)
            {
                FlushMarkdown();
                AppendError(line.ToString(), string.Format(Messages.The_output_is_longer_than_0_lines_The_rest_will_be_skipped, MaxHtmlLines), _currentLine, "CPD-5906", CalcpadErrorKind.Values);
                return;
            }

            if (_parseMode == ParseMode.Markdown)
            {
                if (_mdBuffer.Length == 0)
                    _mdValueChars = 0;

                _mdValueChars += _inserts.LengthOf(line);
                if (_mdBuffer.Length + _mdValueChars + line.Length > MaxMarkdownChars)
                {
                    _htmlLines = MaxHtmlLines;
                    FlushMarkdown();
                    AppendError(line.ToString(), string.Format(Messages.The_output_is_longer_than_0_lines_The_rest_will_be_skipped, MaxHtmlLines), _currentLine, "CPD-5906", CalcpadErrorKind.Values);
                    return;
                }

                _mdBuffer.Append(line).Append('\n');
                _mdLines.Add((_currentLine, _parser.Line));
                return;
            }

            var htmlId = HtmlId;
            var trimmed = line.TrimStart();
            // A table that starts the line takes its id, as any tag does
            if (htmlId.Length > 0)
                _inserts.EditTableAt(trimmed, table => InsertAttribute(table, htmlId));

            if (htmlId.Length == 0 || trimmed.IsEmpty)
                _sb.AppendLine(ExpandImages(line.ToString(), _currentLine));
            else
                _sb.Append(line[..^trimmed.Length])
                   .AppendLine(InsertAttribute(ExpandImages(trimmed.ToString(), _currentLine), htmlId));
        }

        /// <summary>Renders the buffered markdown, tagging each top-level block with its first source line.</summary>
        private void FlushMarkdown()
        {
            if (_mdLines.Count == 0)
                return;

            var document = Markdown.Parse(_mdBuffer.ToString(), MarkdownModePipeline);
            using StringWriter writer = new();
            HtmlRenderer renderer = new(writer);
            MarkdownModePipeline.Setup(renderer);
            var output = writer.GetStringBuilder();
            foreach (var block in document)
            {
                if (_parser.IsCanceled)
                    break;

                renderer.Render(block);
                renderer.Writer.Flush();
                var html = output.ToString().TrimEnd();
                output.Clear();
                if (html.Length == 0)
                    continue;

                html = TablesInDivs(html);
                var (line, sourceLine) = _mdLines[Math.Clamp(block.Line, 0, _mdLines.Count - 1)];
                html = ExpandImages(html, line);
                var attributes = LineAttributes(line, sourceLine);
                _sb.AppendLine(attributes.Length == 0 ? html : InsertAttribute(html, attributes));
            }
            _mdBuffer.Clear();
            _mdLines.Clear();
        }
    }
}
