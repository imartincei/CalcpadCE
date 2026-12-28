using System;
using System.Collections.Generic;
using Calcpad.Core;
using Calcpad.Highlighter.Tokenizer.Models;

namespace Calcpad.Highlighter.Tokenizer
{
    public partial class CalcpadTokenizer
    {
        private IReadOnlyDictionary<string, int> _stringFirstLines;
        private MacroCallMode _defaultMacroCalls = MacroCallMode.Auto;
        private readonly MacroCallsTracker _macroCalls = new();

        // Text of the earlier lines of a continued line, so a literal can span them
        private string _continuedPrefix = string.Empty;
        private List<(int Start, int End)> _literals;
        private int _literalIndex;
        private string _lastStringCallName;

        /// <summary>Sets each declared string's first line, in the numbering of the tokenized text.</summary>
        public void SetStringNames(IReadOnlyDictionary<string, int> firstLines) => _stringFirstLines = firstLines;

        /// <summary>Sets the macro call mode before any <c>#settings</c>.</summary>
        public void SetMacroCalls(MacroCallMode mode) => _defaultMacroCalls = mode;

        /// <summary>Finds the strings declared in text whose macros are already expanded, with the first line of each.</summary>
        public static Dictionary<string, int> FindStringNames(IReadOnlyList<string> lines)
        {
            var names = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < lines.Count; ++i)
            {
                if (StringSyntax.TryReadAssignmentTarget(lines[i], out var name, out var rhsStart) &&
                    StringSyntax.IsStringExpression(lines[i], rhsStart, names.ContainsKey) ||
                    StringSyntax.TryReadDataTarget(lines[i], out name) ||
                    StringSyntax.TryReadUiTarget(lines[i], out name, out _))
                    names.TryAdd(name, i);
            }
            return names;
        }

        private bool MacroCallsOff => _macroCalls.Mode == MacroCallMode.Off;

        private void ResetStringState()
        {
            _macroCalls.Reset(_defaultMacroCalls);
            _continuedPrefix = string.Empty;
            _literals = null;
            _literalIndex = 0;
            _lastStringCallName = null;
        }

        private bool IsDeclaredString(string name) =>
            _stringFirstLines is not null && _stringFirstLines.TryGetValue(name, out var line) && line <= _state.Line;

        // A built-in string function call, a declared string or neither, for a name ending in '$'
        private TokenType ClassifyStringName(string name, bool followedByParen)
        {
            if (MacroCallsOff || _definedMacros.Contains(name))
                return TokenType.None;

            if (StringCalculator.IsFunction(name))
                return followedByParen ? TokenType.Function : TokenType.None;

            return IsDeclaredString(name) ? TokenType.StringVariable : TokenType.None;
        }

        private bool IsFollowedBy(char c)
        {
            var text = _state.Text.Span;
            var pos = _state.TokenStartColumn + _builder.Length;
            return pos < text.Length && text[pos] == c;
        }

        private void TrackMacroCalls(ReadOnlySpan<char> trimmed)
        {
            if (StartsWithKeyword(trimmed, "#settings"))
                _macroCalls.EnterSettings(trimmed["#settings".Length..]);
            else if (StartsWithKeyword(trimmed, "#end settings"))
                _macroCalls.ExitSettings();
        }

        private static bool StartsWithKeyword(ReadOnlySpan<char> s, string keyword) =>
            s.StartsWith(keyword, StringComparison.OrdinalIgnoreCase) &&
            (s.Length == keyword.Length || char.IsWhiteSpace(s[keyword.Length]) || s[keyword.Length] == '{');

        /// <summary>Finds the string literals of a line, with the earlier lines of a continued line as context.</summary>
        private void FindLiterals(ReadOnlySpan<char> line)
        {
            _literals = null;
            _literalIndex = 0;
            var prefix = _continuedPrefix;
            var limit = line.Length;
            var last = line.TrimEnd().Length - 1;
            var isContinued = last > 0 && line[last] == '_' && line[last - 1] == ' ';
            if (isContinued)
                limit = last - 1;

            _continuedPrefix = isContinued ? string.Concat(prefix, line[..limit]) : string.Empty;
            if (MacroCallsOff || _inMacroDefinition || line.IndexOfAny('\'', '"') < 0 && prefix.AsSpan().IndexOfAny('\'', '"') < 0)
                return;

            var full = string.Concat(prefix, line);
            var span = full.AsSpan();
            var skip = 0;
            var trimmed = span.TrimStart();
            if (trimmed.Length > 0 && trimmed[0] == '#')
            {
                skip = ConditionKeywordEnd(span);
                if (skip < 0)
                    return;
            }

            var found = StringSyntax.FindLiterals(span[skip..], _definedMacros.Contains, skip > 0);
            if (skip > 0)
                AddTextCondition(span[skip..], found);
            for (var i = 0; i < found.Count; ++i)
                found[i] = (found[i].Start + skip, found[i].End + skip);

            if (found.Count == 0)
                return;

            _literals = [];
            foreach (var (start, end) in found)
            {
                var s = Math.Max(start - prefix.Length, 0);
                var e = Math.Min(end - prefix.Length, limit);
                if (e > s)
                    _literals.Add((s, e));
            }
        }

        // A wholly text condition has literals that would otherwise read as comments
        private void AddTextCondition(ReadOnlySpan<char> s, List<(int Start, int End)> found)
        {
            var length = StringSyntax.ReadTextCondition(s, IsDeclaredString, _ => true);
            if (length < 0)
                return;

            found.RemoveAll(f => f.Start < length);
            var at = 0;
            for (var i = 0; i < length; ++i)
            {
                if (s[i] is not ('\'' or '"'))
                    continue;

                var end = StringSyntax.LiteralEnd(s, i);
                found.Insert(at++, (i, end));
                i = end - 1;
            }
        }

        // The end of "#if", "#else if" or "#while", of "#UI" with its JSON block, or -1 for any other directive
        private static int ConditionKeywordEnd(ReadOnlySpan<char> s)
        {
            var offset = s.Length - s.TrimStart().Length;
            var t = s[offset..];
            if (StartsWithKeyword(t, "#UI"))
            {
                var open = t["#UI".Length..].TrimStart();
                if (open.Length == 0 || open[0] != '{')
                    return offset + "#UI".Length;

                var close = open.IndexOf('}');
                return close < 0 ? -1 : s.Length - open.Length + close + 1;
            }
            foreach (var keyword in (ReadOnlySpan<string>)["#if", "#else if", "#while"])
            {
                if (StartsWithKeyword(t, keyword))
                    return offset + keyword.Length;
            }
            return -1;
        }

        private bool TryEmitLiteral(int i, ReadOnlySpan<char> text, out int next)
        {
            next = i;
            if (_literals is null)
                return false;

            while (_literalIndex < _literals.Count && _literals[_literalIndex].Start < i)
                ++_literalIndex;

            if (_literalIndex >= _literals.Count || _literals[_literalIndex].Start != i ||
                _state.MacroArgs > 0 || _state.TextComment != '\0' ||
                _state.CurrentType is TokenType.Include or TokenType.FilePath or TokenType.SettingsJson)
                return false;

            var end = Math.Min(_literals[_literalIndex++].End, text.Length);
            Append(_state.CurrentType);
            _state.TokenStartColumn = i;
            _builder.Append(text[i..end]);
            Append(TokenType.StringLiteral);
            _state.CurrentType = TokenType.None;
            _state.PreviousType = TokenType.StringLiteral;
            _state.IsLeading = false;
            _state.IsUnits = false;
            next = end;
            return true;
        }
    }
}
