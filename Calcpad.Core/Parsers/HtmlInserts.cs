using System;
using System.Collections.Generic;
using System.Text;
using System.Web;

namespace Calcpad.Core
{
    // Js: a JavaScript literal. Table: htmltable$ markup, held back from Markdown.
    internal enum InsertKind { Text, Js, Table }

    internal sealed record InsertedValue(string Value, InsertKind Kind, int Line, int SourceLine, bool IsVisible, bool ExpandsImages);

    /// <summary>
    /// String values stand in the output as markers. They are written last, when the whole
    /// report shows whether each one is in text, in a script, or inside a tag.
    /// </summary>
    internal sealed partial class HtmlInserts
    {
        private const char Open = '\uE000';
        private const char Close = '\uE001';
        // Markdig percent-encodes a link address
        private const string EncodedOpen = "%EE%80%80";
        private const string EncodedClose = "%EE%80%81";
        private readonly List<InsertedValue> _values = [];
        private string _nonce = string.Empty;

        internal int Count => _values.Count;
        internal int Length { get; private set; }

        internal void Clear()
        {
            _values.Clear();
            _nonce = Guid.NewGuid().ToString("N")[..8];
            Length = 0;
        }

        // How much the markers in a text will grow it
        internal int LengthOf(ReadOnlySpan<char> text)
        {
            if (_values.Count == 0 || text.IndexOf(Open) < 0)
                return 0;

            var s = text.ToString();
            var length = 0;
            for (var i = 0; i < s.Length; ++i)
                if (TryReadMarker(s, i, out var value, out _))
                    length += value.Value.Length;

            return length;
        }

        internal static string Strip(string value) =>
            value.AsSpan().IndexOfAny(Open, Close) < 0 ? value : value.Replace($"{Open}", "").Replace($"{Close}", "");

        internal string Add(InsertedValue value)
        {
            _values.Add(value with { Value = Strip(value.Value) });
            Length += value.Value.Length;
            return $"{Open}{_nonce}-{_values.Count - 1}{Close}";
        }

        internal bool HasTable(string html)
        {
            for (var i = 0; i < html.Length; ++i)
                if (TryReadMarker(html, i, out var value, out _) && value.Kind == InsertKind.Table)
                    return true;

            return false;
        }

        internal void EditTableAt(ReadOnlySpan<char> text, Func<string, string> edit)
        {
            if (_values.Count == 0 || text.IsEmpty || text[0] != Open)
                return;

            var s = text.ToString();
            if (TryReadMarker(s, 0, out var value, out _) && value.Kind == InsertKind.Table)
                _values[_values.IndexOf(value)] = value with { Value = edit(value.Value) };
        }

        private bool TryReadMarker(string html, int i, out InsertedValue value, out int end)
        {
            value = null;
            end = i;
            string close;
            int k;
            if (html[i] == Open)
            {
                k = i + 1;
                close = $"{Close}";
            }
            else if (html[i] == '%' && html.AsSpan(i).StartsWith(EncodedOpen, StringComparison.OrdinalIgnoreCase))
            {
                k = i + EncodedOpen.Length;
                close = EncodedClose;
            }
            else
                return false;

            if (!html.AsSpan(k).StartsWith(_nonce, StringComparison.Ordinal))
                return false;

            k += _nonce.Length + 1;
            var n = 0;
            while (k < html.Length && char.IsAsciiDigit(html[k]))
                n = 10 * n + (html[k++] - '0');

            if (n >= _values.Count || k >= html.Length || !html.AsSpan(k).StartsWith(close, StringComparison.OrdinalIgnoreCase))
                return false;

            value = _values[n];
            end = k + close.Length;
            return true;
        }

        /// <param name="expandImage">The full path of an image address from a string, or null.</param>
        /// <param name="onTagName">The HTML to show for a string used as a tag name.</param>
        internal string Resolve(string html, Func<InsertedValue, string, string> expandImage,
            Func<InsertedValue, string> onTagName)
        {
            var writer = new Writer(html.Length + Length, expandImage, onTagName);
            for (var i = 0; i < html.Length;)
            {
                if (!TryReadMarker(html, i, out var value, out var end))
                {
                    writer.Write(html[i++], null);
                    continue;
                }
                writer.Insert(value);
                i = end;
            }
            writer.FlushErrors();
            return writer.ToString();
        }

        // Every character as a reference, so it can neither end a value nor start an attribute
        private static string EncodeAll(string value, bool keepAlphanumerics)
        {
            var sb = new StringBuilder(value.Length * 6);
            foreach (var rune in value.EnumerateRunes())
                if (keepAlphanumerics && rune.IsAscii && char.IsAsciiLetterOrDigit((char)rune.Value))
                    sb.Append((char)rune.Value);
                else
                    sb.Append("&#").Append(rune.Value).Append(';');

            return sb.ToString();
        }
    }
}
