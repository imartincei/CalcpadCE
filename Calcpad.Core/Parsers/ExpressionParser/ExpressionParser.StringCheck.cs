using System;
using System.Collections.Generic;

namespace Calcpad.Core
{
    // The check pass over lines that use strings
    public partial class ExpressionParser
    {
        // Check pass: everything a text expression reads, without its value
        private void CheckText(string expression)
        {
            foreach (var part in StringSyntax.SplitTopLevel(Unwrap(expression), '+'))
            {
                var t = part.Trim();
                if (t.Length == 0)
                    continue;

                if (t[0] is '\'' or '"')
                {
                    var end = StringSyntax.LiteralEnd(t, 0);
                    if (end < 0)
                        throw Exceptions.UnterminatedStringLiteral();

                    if (end < t.Length)
                        CheckNumber(t);
                }
                else if (t[0] == '[' && StringSyntax.IsTableLiteral(t, IsDeclaredString))
                {
                    foreach (var row in StringSyntax.SplitTopLevel(t[1..^1], '|'))
                        foreach (var cell in StringSyntax.SplitTopLevel(row, ';'))
                            CheckText(cell);
                }
                else if (t[0] == '(' && StringSyntax.FindClose(t, 0) == t.Length - 1 && IsText(t))
                    CheckText(t);
                else if (!TryReadCall(t, out var name, out var args) || name == StringCalculator.Eval)
                    CheckNumber(t);
                else if (StringCalculator.IsFunction(name))
                {
                    if (args is null)
                        throw Exceptions.UndefinedMacro(name);

                    CheckCall(name, args);
                }
                else if (!_declaredStrings.Contains(name))
                    throw Exceptions.UndefinedMacro(name);
                else if (args is null)
                    continue;
                else if (_tableNames.Contains(name) || IsMixedKind(name))
                {
                    foreach (var index in SplitArguments(args))
                        CheckNumber(index);
                }
                else
                    CheckNumber(t);
            }
        }

        private void CheckCall(string name, string args)
        {
            ThrowIfRaw(name, args);

            var list = SplitArguments(name, args);
            CheckArity(name, list.Count);
            if (name == HtmlTable && list.Count == 3)
                ThrowIfNotAClass(list[2]);

            CheckFormat(name, list);
            var wasTypeQuery = _isTypeQuery;
            _isTypeQuery |= name == "typeOf$";
            foreach (var arg in list)
                CheckText(arg);

            _isTypeQuery = wasTypeQuery;
        }

        // The format of js$ and string$, when it is a literal
        private void CheckFormat(string name, List<string> args)
        {
            if (name is not (StringCalculator.Js or "string$") || args.Count != 3 ||
                !TryReadLiteral(args[2], out var format) || format.AsSpan().IsWhiteSpace())
                return;

            // Ignored for a text or a table
            var x = args[0].Trim();
            if (IsText(x) || (x.StartsWith('[') ? StringSyntax.IsTableLiteral(x, IsDeclaredString) : IsTableShape(x)))
                return;

            ThrowIfInvalidFormat(name, !TryReadLiteral(args[1], out var withUnits) || IsTrue(withUnits), format.Trim());
        }

        private static bool TryReadLiteral(string arg, out string value)
        {
            var t = arg.Trim();
            var isLiteral = t.Length > 1 && t[0] is '\'' or '"' && StringSyntax.LiteralEnd(t, 0) == t.Length;
            value = isLiteral ? StringSyntax.Unescape(t) : null;
            return isLiteral;
        }

        private void CheckNumber(string expression)
        {
            var (isDynamic, isUncheckable) = (_isDynamicEval, _isUncheckable);
            _isDynamicEval = _isUncheckable = false;
            var text = expression;
            if (HasStringMarker(text))
                text = Rewrite(text);

            if (_isTypeQuery)
            {
                try
                {
                    ParseAndDefine(text);
                }
                catch (MathParserException)
                {
                    _parser.ResetStack();
                }
                ClearReads();
            }
            else
            {
                ParseAndDefine(text);
                TakeReadNames(_currentLine, _parser.Line, source: _checkToken);
            }
            (_isDynamicEval, _isUncheckable) = (isDynamic, isUncheckable);
        }

        // As a run does, so a custom unit can be written twice
        private void ParseAndDefine(string text)
        {
            if (ParseChecked(text))
                _parser.DefineCustomUnits();
        }

        // With an unknown eval$ text the placeholder may not parse, which is no error
        private bool ParseChecked(string expression)
        {
            if (!_isDynamicEval)
            {
                _parser.Parse(expression);
                return true;
            }
            if (!_isUncheckable)
            {
                try
                {
                    _parser.Parse(expression);
                    return true;
                }
                catch (MathParserException)
                {
                    _parser.ResetStack();
                }
            }
            ClearReads();
            return false;
        }

        // Check pass: an expression that uses strings. Returns what is left to parse, or null.
        private string CheckMathToken(string text)
        {
            // raw$ alone on a line is the one place it is allowed here
            if (TryReadCall(text.Trim(), out var name, out var args) && name == StringCalculator.Raw && args is not null)
            {
                CheckText(RawArgument(args));
                return null;
            }
            if (IsTableShape(text) || IsWholeString(text))
            {
                CheckText(text);
                return null;
            }
            NoteEvalNames(text);
            _isDynamicEval = _isUncheckable = false;
            var eq = IndexOfTopLevelAssignment(text);
            var lhs = eq < 0 ? string.Empty : text[..eq].Trim();
            if (lhs.Contains(StringCalculator.Eval, StringComparison.Ordinal) &&
                !StringSyntax.TryReadAssignmentTarget(text, out _, out _))
            {
                Rewrite(lhs);
                if (_isDynamicEval)
                {
                    // Parameters are unknown, so a function body is skipped
                    if (!lhs.EndsWith(')'))
                        CheckNumber(text[(eq + 1)..]);

                    return null;
                }
            }
            SubstituteStrings(text, out var result);
            if (!_isDynamicEval)
                return result;

            if (ParseChecked(result))
                TrackFunctionDefinition(false);
            else if (IsPlainName(lhs))
                _checkDefined.Add(lhs);
            else if (lhs.EndsWith(')') && lhs.IndexOf('(') > 0 && IsPlainName(lhs.AsSpan(0, lhs.IndexOf('('))) && !HasStringMarker(lhs))
                _parser.Parse(lhs + " = 0");

            TakeReadNames(_currentLine, _parser.Line, isFunction: _parser.IsFunctionDefinition, source: _checkToken);
            return null;
        }

        // Check pass: argument counts of built-in calls and unterminated literals
        private static void CheckStringCalls(string t)
        {
            for (var i = 0; i < t.Length;)
            {
                var c = t[i];
                if (c == '\'' || c == '"')
                {
                    var end = StringSyntax.LiteralEnd(t, i);
                    if (end < 0)
                        throw Exceptions.UnterminatedStringLiteral();

                    i = end;
                }
                else if (StringSyntax.IsNameChar(c))
                {
                    var isName = StringSyntax.TryReadName(t, i, out var start, out var next);
                    var name = isName ? t.Substring(start, next - start) : null;
                    var close = -1;
                    if (isName && StringCalculator.IsFunction(name) && next < t.Length && t[next] == '(')
                        close = StringSyntax.FindClose(t, next);

                    if (close < 0)
                    {
                        i = next;
                        continue;
                    }
                    var inner = t.Substring(next + 1, close - next - 1);
                    CheckArity(name, SplitArguments(name, inner).Count);
                    CheckStringCalls(inner);
                    i = close + 1;
                }
                else
                    ++i;
            }
        }
    }
}
