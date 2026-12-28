using System;
using System.Collections.Generic;
using System.Text;
using System.Web;

namespace Calcpad.Core
{
    public partial class ExpressionParser
    {
        private readonly Dictionary<string, string> _strings = new(StringComparer.Ordinal);
        private readonly Dictionary<string, StringTable> _tables = new(StringComparer.Ordinal);
        // Names seen in assignments, strings and tables, with or without a value yet
        private readonly HashSet<string> _declaredStrings = new(StringComparer.Ordinal);
        // The declared names that currently hold a table
        private readonly HashSet<string> _tableNames = new(StringComparer.Ordinal);
        // Check pass: names assigned both a string and a table, whose kind then depends on the branch
        private readonly HashSet<string> _mixedKinds = new(StringComparer.Ordinal);
        private readonly MacroCallsTracker _macroCalls = new();

        private const char CommentMark = '\u0001';

        private bool StringsActive => _macroCalls.Mode != MacroCallMode.Off;

        private bool IsDeclaredString(string name) => _declaredStrings.Contains(name);

        internal void SetString(string name, string text)
        {
            _declaredStrings.Add(name);
            _tableNames.Remove(name);
            _tables.Remove(name);
            _strings[name] = text;
        }

        internal void SetTable(string name, StringTable table)
        {
            _declaredStrings.Add(name);
            _tableNames.Add(name);
            _strings.Remove(name);
            _tables[name] = table;
        }

        private void NoteKind(string name, bool isTable, bool wasDeclared)
        {
            if (wasDeclared && _tableNames.Contains(name) != isTable)
                _mixedKinds.Add(name);
        }

        private void DeclareText(string name, bool isTable)
        {
            if (_isCheck)
                NoteKind(name, isTable, _declaredStrings.Contains(name));

            _declaredStrings.Add(name);
            if (isTable)
                _tableNames.Add(name);
            else
                _tableNames.Remove(name);
        }

        internal bool TryGetTable(string name, out StringTable table) => _tables.TryGetValue(name, out table);

        private readonly record struct Operand(string Value, int Start, int End, bool IsString);

        private void ResetStrings()
        {
            _strings.Clear();
            _tables.Clear();
            _declaredStrings.Clear();
            _tableNames.Clear();
            _mixedKinds.Clear();
            _macroCalls.Reset(Settings.MacroCalls);
            _evalNames.Clear();
            _isAnyNameCreated = _isTypeQuery = false;
        }

        // Mirrors MacroParser, which reads every #settings line, taken or not
        private void TrackMacroCalls(Keyword keyword, ReadOnlySpan<char> s)
        {
            if (keyword == Keyword.Settings)
                _macroCalls.EnterSettings(s[SettingsKeyword.Length..]);
            else if (keyword == Keyword.End_Settings)
                _macroCalls.ExitSettings();
        }

        // A quote, or a $ after a name; a leading $ is a block command like $Root
        private static bool HasStringMarker(ReadOnlySpan<char> s)
        {
            for (var i = 0; i < s.Length; ++i)
                if (s[i] is '\'' or '"' || s[i] == '$' && i > 0 && StringSyntax.IsNameChar(s[i - 1]))
                    return true;

            return false;
        }

        // A literal, a declared name or a built-in call; other $ text is left to the math parser
        private bool UsesStrings(string t)
        {
            for (var i = 0; i < t.Length;)
            {
                var c = t[i];
                if (c == '\'' || c == '"')
                    return true;

                if (!StringSyntax.IsNameChar(c))
                {
                    ++i;
                    continue;
                }
                if (StringSyntax.TryReadName(t, i, out var start, out i))
                {
                    var name = t.Substring(start, i - start);
                    if (_declaredStrings.Contains(name) || StringCalculator.IsFunction(name) && i < t.Length && t[i] == '(')
                        return true;
                }
            }
            return false;
        }

        // A name ending in $ that is neither declared nor a built-in function
        private string FindUndeclaredString(string t)
        {
            var i = StringSyntax.TryReadAssignmentTarget(t, out _, out var rhs) ? rhs : 0;
            while (i < t.Length)
            {
                if (t[i] is '\'' or '"')
                {
                    var end = StringSyntax.LiteralEnd(t, i);
                    if (end < 0)
                        return null;

                    i = end;
                }
                else if (!StringSyntax.IsNameChar(t[i]))
                    ++i;
                else if (StringSyntax.TryReadName(t, i, out var start, out i))
                {
                    var name = t.Substring(start, i - start);
                    if (!_declaredStrings.Contains(name) && !StringCalculator.IsFunction(name))
                        return name;
                }
            }
            return null;
        }

        private bool HeaderUsesStrings(string text) =>
            StringsActive && HasStringMarker(text) && (UsesStrings(text) || FindUndeclaredString(text) is not null);

        // The loop header text with strings replaced by their current values
        private string SubstituteHeader(ReadOnlySpan<char> header)
        {
            var text = header.ToString();
            return StringsActive && HasStringMarker(text) && SubstituteStrings(text, out var result, false) ? result : text;
        }

        // A function definition has no value, so the last result would be taken
        private void ThrowIfNoValue(ReadOnlySpan<char> source)
        {
            if (StringsActive && HasStringMarker(source) && _parser.IsFunctionDefinition)
                throw Exceptions.InvalidFunctionDefinition();
        }

        private void CheckMath(string text)
        {
            _isDynamicEval = _isUncheckable = false;
            _checkToken = null;
            NoteEvalNames(text);
            SubstituteStrings(text, out var result, false);
            ParseChecked(result);
        }

        // Check pass and display: a header that uses strings is shown as written
        private string HeaderHtml(ReadOnlySpan<char> header)
        {
            var text = header.ToString();
            if (StringsActive && HasStringMarker(text) && _isCheck)
            {
                CheckMath(text);
                return string.Empty;
            }
            if (HeaderUsesStrings(text))
                return HttpUtility.HtmlEncode(text);

            _parser.Parse(text);
            return _parser.ToHtml();
        }

        private int TextConditionLength(ReadOnlySpan<char> s) =>
            StringsActive ? StringSyntax.ReadTextCondition(s, IsDeclaredString, _tableNames.Contains) : -1;

        // False for '' and 'false' in any case
        private bool EvalTextCondition(string condition)
        {
            var text = EvalText(condition);
            return text.Length > 0 && !text.Equals("false", StringComparison.OrdinalIgnoreCase);
        }

        private void CheckTextCondition(string condition)
        {
            CheckStringCalls(condition);
            CheckText(condition);
        }

        /// <summary>Turns strings in an expression into math. Text pasted by eval$ is not read again.</summary>
        /// <param name="allLiterals">False for a whole line, where some quotes start comments.</param>
        /// <returns>False when the text has nothing to replace.</returns>
        private bool SubstituteStrings(string text, out string result, bool allLiterals = true, bool isCondition = true)
        {
            result = text;
            // An undefined name is reported before what is done with the others
            if (FindUndeclaredString(text) is string undeclared)
                throw Exceptions.UndefinedMacro(undeclared);

            if (StringSyntax.TryReadAssignmentTarget(text, out var target, out _))
                throw Exceptions.StringNameNeedsStringValue(target);

            var comments = new List<string>();
            var rewritten = Rewrite(allLiterals ? text : MaskComments(text, comments, isCondition));
            for (var i = 0; i < comments.Count; ++i)
                rewritten = rewritten.Replace($"{CommentMark}{i}{CommentMark}", comments[i]);

            if (string.Equals(rewritten, text, StringComparison.Ordinal))
                return false;

            result = rewritten;
            return true;
        }

        // Quotes that are not literals are left to the math parser as written
        private static string MaskComments(string text, List<string> comments, bool isCondition)
        {
            if (text.AsSpan().IndexOfAny('\'', '"') < 0)
                return text;

            var literals = StringSyntax.FindLiterals(text, isCondition: isCondition);
            var sb = new StringBuilder(text.Length);
            var l = 0;
            for (var i = 0; i < text.Length; ++i)
            {
                if (l < literals.Count && literals[l].Start == i)
                {
                    var end = literals[l++].End;
                    sb.Append(text, i, end - i);
                    i = end - 1;
                }
                else if (text[i] is '\'' or '"')
                {
                    var end = StringSyntax.LiteralEnd(text, i);
                    if (end < 0)
                        end = text.Length;

                    sb.Append(CommentMark).Append(comments.Count).Append(CommentMark);
                    comments.Add(text[i..end]);
                    i = end - 1;
                }
                else
                    sb.Append(text[i]);
            }
            return sb.ToString();
        }

        // The first quote that is not a string literal, or -1
        private int FindCommentStart(ReadOnlySpan<char> s, bool anyQuote)
        {
            if (!StringsActive)
                return anyQuote ? s.IndexOfAny('\'', '"') : s.IndexOf('\'');

            var literals = StringSyntax.FindLiterals(s, isCondition: true);
            var l = 0;
            for (var i = 0; i < s.Length; ++i)
            {
                if (l < literals.Count && literals[l].Start == i)
                {
                    i = literals[l++].End - 1;
                    continue;
                }
                if (s[i] == '\'' || anyQuote && s[i] == '"')
                    return i;
            }
            return -1;
        }

        private bool ParseStringAssignment(ReadOnlySpan<char> s, int lineOffset)
        {
            _checkToken = null;
            string name, indexArgs = null;
            int rhsStart;
            if (StringSyntax.TryReadAssignmentTarget(s, out name, out rhsStart))
            {
                if (!StringSyntax.IsStringExpression(s, rhsStart, IsDeclaredString))
                    return ParseNumericToStringName(s, lineOffset, name);
            }
            else if (!StringSyntax.TryReadElementTarget(s, out name, out indexArgs, out rhsStart) || !_declaredStrings.Contains(name))
                return ParseMissingDollar(s, lineOffset);
            // s$(x) = on a string is math, so it is left to the math path
            else if (!_tableNames.Contains(name) && !_mixedKinds.Contains(name) && SplitArguments(indexArgs).Count != 2)
                return false;

            _condition.SetCondition(-1);
            var end = StringSyntax.ReadStringExpression(s, rhsStart, IsDeclaredString, out _, out var unterminated);
            var rhs = s[rhsStart..end].ToString();
            var isElement = indexArgs is not null;
            var wasDeclared = _declaredStrings.Contains(name);
            if (!isElement)
                _declaredStrings.Add(name);

            try
            {
                if (_isCheck)
                {
                    if (!isElement)
                    {
                        _checkDefined.Add(name);
                        NoteKind(name, IsTableShape(rhs), wasDeclared);
                        if (IsTableShape(rhs))
                            _tableNames.Add(name);
                        else
                            _tableNames.Remove(name);
                    }
                    if (unterminated)
                        throw Exceptions.UnterminatedStringLiteral();

                    _lineOffset = lineOffset;
                    _checkToken = new Token(s.ToString(), TokenTypes.Expression) { Start = 0 };
                    CheckStringCalls(rhs);
                    if (isElement)
                    {
                        CheckStringCalls(indexArgs);
                        if (!_tableNames.Contains(name) && !_mixedKinds.Contains(name))
                            throw Exceptions.NotATable(name, true);

                        foreach (var index in SplitArguments(indexArgs))
                            CheckNumber(index);
                    }
                    CheckText(rhs);
                }
                else if (!IsEnabled())
                    return true;
                else if (_calculate)
                {
                    if (unterminated)
                        throw Exceptions.UnterminatedStringLiteral();

                    if (isElement)
                        AssignElement(name, indexArgs, rhs);
                    else
                        AssignString(name, rhs, s);
                }
                else if (_isVisible && _isVal != 1 && _htmlLines < MaxHtmlLines)
                {
                    ++_htmlLines;
                    _sb.AppendLine($"<p{HtmlId}>{HttpUtility.HtmlEncode(s.ToString())}</p>");
                }
            }
            catch (MathParserException ex)
            {
                _parser.ResetStack();
                // Points at the name, as the linter's own check does
                var (from, to) = ex.Code == "CPD-3216" && ex.Name is not null ? FindName(s.ToString(), ex.Name) : (-1, -1);
                var (start, stop) = lineOffset < 0 ? (-1, -1) : ErrorColumns(lineOffset, s, from, to);
                AppendError(s.ToString(), ex, _currentLine, start, stop);
            }
            return true;
        }

        // x = 'text' is an error that points at the name
        private bool ParseMissingDollar(ReadOnlySpan<char> s, int lineOffset)
        {
            if (!_isCheck && !IsEnabled() || !StringSyntax.TryReadMissingDollar(s, out var from, out var to))
                return false;

            _condition.SetCondition(-1);
            _parser.ResetStack();
            var name = s[from..to].ToString();
            if (_isCheck)
                _checkDefined.Add(name);

            var (start, stop) = lineOffset < 0 ? (-1, -1) : (lineOffset + from, lineOffset + to);
            AppendError(s.ToString(), Exceptions.StringNameNeedsDollar(name), _currentLine, start, stop);
            return true;
        }

        // A $ name given a value that is not a string: the error, or false when nothing runs
        private bool ParseNumericToStringName(ReadOnlySpan<char> s, int lineOffset, string name)
        {
            if (!_isCheck && !(_calculate && IsEnabled()))
                return false;

            _condition.SetCondition(-1);
            _parser.ResetStack();
            var ex = FindUndeclaredString(s.ToString()) is string undeclared
                ? Exceptions.UndefinedMacro(undeclared)
                : Exceptions.StringNameNeedsStringValue(name);
            var (start, stop) = lineOffset < 0 ? (-1, -1) : ErrorColumns(lineOffset, s, -1, -1);
            AppendError(s.ToString(), ex, _currentLine, start, stop);
            return true;
        }

        private void AssignString(string name, string rhs, ReadOnlySpan<char> line)
        {
            var isTable = TryEvalTable(rhs, out var table);
            if (isTable)
                SetTable(name, table);
            else
                SetString(name, EvalText(rhs));

            if (Trace is not null)
            {
                Trace.CurrentExpression = line.ToString();
                Trace.PendingTarget = name;
                Trace.Assign(name, isTable ? TraceValueKind.Table : TraceValueKind.String, _parser.Line);
            }
        }

        private void AssignElement(string name, string indexArgs, string rhs)
        {
            if (!_tables.TryGetValue(name, out var table))
                throw Exceptions.NotATable(name, true);

            var (row, col) = ReadIndexes(indexArgs);
            table.SetCell(name, row, col, EvalText(rhs));
        }

        private (int Row, int Col) ReadIndexes(string argsText)
        {
            var args = StringSyntax.SplitTopLevel(argsText, ';');
            if (args.Count != 2)
                throw Exceptions.StringFunctionArguments();

            return (EvalIndex(args[0]), EvalIndex(args[1]));
        }

        private string ReadElement(string name, string argsText)
        {
            if (!_tables.TryGetValue(name, out var table))
                throw Exceptions.NotATable(name);

            var (row, col) = ReadIndexes(argsText);
            return table.Cell(name, row, col);
        }

        private string StringValue(string name) =>
            _strings.TryGetValue(name, out var value) ? value : throw Exceptions.UndefinedMacro(name);

        private bool TryReadOperand(string t, int i, out Operand operand)
        {
            operand = default;
            var c = t[i];
            if (c == '\'' || c == '"')
            {
                var end = StringSyntax.LiteralEnd(t, i);
                if (end < 0)
                    throw Exceptions.UnterminatedStringLiteral();

                operand = new(StringSyntax.Unescape(t.AsSpan(i, end - i)), i, end, true);
                return true;
            }
            if (!StringSyntax.TryReadName(t, i, out var nameStart, out var k) || nameStart != i)
                return false;

            var name = t.Substring(i, k - i);
            if (StringCalculator.IsFunction(name))
            {
                if (name == StringCalculator.Eval || k >= t.Length || t[k] != '(')
                    return false;

                var close = StringSyntax.FindClose(t, k);
                if (close < 0)
                    return false;

                var value = EvalCall(name, t.Substring(k + 1, close - k - 1));
                operand = new(value, i, close + 1, !StringCalculator.ReturnsNumeric(name));
                return true;
            }
            if (!_declaredStrings.Contains(name))
                return false;

            if (_tableNames.Contains(name))
            {
                if (k >= t.Length || t[k] != '(' || StringSyntax.FindClose(t, k) is var end && end < 0)
                    throw Exceptions.TableUsedAsString(name);

                operand = new(ReadElement(name, t.Substring(k + 1, end - k - 1)), i, end + 1, true);
                return true;
            }
            operand = new(StringValue(name), i, k, true);
            return true;
        }

        // operand ('+' operand)*
        private bool TryReadChain(string t, int start, out List<Operand> chain)
        {
            chain = [];
            var pos = start;
            while (pos < t.Length && TryReadOperand(t, pos, out var operand))
            {
                chain.Add(operand);
                var p = SkipSpaces(t, operand.End);
                if (p >= t.Length || t[p] != '+')
                    break;

                pos = SkipSpaces(t, p + 1);
            }
            return chain.Count > 0;
        }

        private static string Join(List<Operand> chain)
        {
            var sb = new StringBuilder();
            foreach (var o in chain)
                sb.Append(o.Value);

            return sb.ToString();
        }

        /// <summary>The text of a token that is only declared names, string function calls and literals joined by +.</summary>
        private bool TryGetWholeString(string token, out string text)
        {
            text = null;
            var t = token.Trim();
            if (!IsWholeString(t) || !TryReadChain(t, 0, out var chain) || chain[^1].End != t.Length)
                return false;

            text = Join(chain);
            return true;
        }

        // The shape TryGetWholeString reads, without its values
        private bool IsWholeString(string token)
        {
            var hasText = false;
            foreach (var part in StringSyntax.SplitTopLevel(token, '+'))
            {
                var t = part.Trim();
                if (t.Length == 0)
                    return false;

                if (t[0] is '\'' or '"')
                {
                    if (StringSyntax.LiteralEnd(t, 0) != t.Length)
                        return false;

                    hasText = true;
                }
                else if (!TryReadCall(t, out var name, out var args) || name == StringCalculator.Eval ||
                    (StringCalculator.IsFunction(name) ? args is null : !_declaredStrings.Contains(name)))
                    return false;
                else
                    hasText |= !StringCalculator.ReturnsNumeric(name);
            }
            // As in a run, the first part must be a name
            return hasText && StringSyntax.IsNameChar(token.Trim()[0]);
        }

        private string EvalCall(string name, string argsText)
        {
            ThrowIfRaw(name, argsText);
            var args = SplitArguments(name, argsText);
            CheckArity(name, args.Count);
            if (StringCalculator.ReturnsTable(name))
                throw Exceptions.TableUsedAsString($"{name}({argsText})");

            switch (name)
            {
                case StringCalculator.Js:
                {
                    if (TryEvalTable(args[0], out var jsTable))
                        return ToJs(jsTable);

                    if (IsText(args[0]))
                        return ToJs(EvalText(args[0]));

                    var (withUnits, format) = EvalNumberOptions(name, args);
                    EvalNumeric(args[0]);
                    return EscapeDollar(_parser.ResultAsJson(withUnits, format));
                }
                case "join$":
                    return EvalTable(args[0]).Join(args.Count > 1 ? EvalText(args[1]) : string.Empty, args.Count > 2 ? EvalText(args[2]) : string.Empty);
                case "rowToStringArray$":
                    return EvalTable(args[0]).RowToJson(name, EvalIndex(args[1]));
                case "colToStringArray$":
                    return EvalTable(args[0]).ColToJson(name, EvalIndex(args[1]));
                case "tableToStringArray$":
                    return EvalTable(args[0]).ToJson();
                case "htmltable$":
                    {
                    var headerRows = args.Count > 1 ? EvalIndex(args[1]) : 0;
                    if (args.Count < 3)
                        return EvalTable(args[0]).ToHtmlTable(headerRows);

                    ThrowIfNotAClass(args[2]);
                    return EvalTable(args[0]).ToHtmlTable(headerRows, EvalText(args[2]));
                }
                case "val$" when TryEvalTable(args[0], out var valTable):
                    return valTable.ToMatrixLiteral(args.Count == 2 && IsTrue(EvalText(args[1])));
                case "string$":
                {
                    if (IsText(args[0]))
                        return EvalText(args[0]);

                    var (withUnits, format) = EvalNumberOptions(name, args);
                    EvalNumeric(args[0]);
                    if (_parser.ResultIsArray)
                        throw Exceptions.TableUsedAsString($"{name}({argsText})");

                    return _parser.ResultAsText(withUnits, format);
                }
                case "typeOf$":
                    return TypeOf(args[0]);
                case "val$" when args.Count == 2:
                {
                    var keepUnits = IsTrue(EvalText(args[1]));
                    var raw = EvalText(args[0]);
                    return keepUnits ? raw : StringCalculator.Evaluate("val$", [raw]);
                }
                default:
                {
                    var values = new string[args.Count];
                    for (var i = 0; i < values.Length; ++i)
                        values[i] = EvalText(args[i]);

                    return StringCalculator.Evaluate(name, values);
                }
            }
        }

        private void ThrowIfNotAClass(string arg)
        {
            var t = arg.Trim();
            if (!IsText(t) || IsTableShape(t) && !IsMixedKind(Unwrap(t)))
                throw Exceptions.ClassNeedsText();
        }

        private static void CheckArity(string name, int count)
        {
            if (StringCalculator.TryGetArity(name, out var min, out var max) && (count < min || count > max))
                throw Exceptions.StringFunctionArguments();
        }

        // The keepUnits and format arguments of js$ and string$. Read them before the value, which they would overwrite.
        private (bool WithUnits, string Format) EvalNumberOptions(string name, List<string> args)
        {
            var withUnits = args.Count > 1 && IsTrue(EvalText(args[1]));
            var format = args.Count > 2 ? EvalText(args[2]).Trim() : string.Empty;
            if (format.Length == 0)
                return (withUnits, null);

            ThrowIfInvalidFormat(name, withUnits, format);
            return (withUnits, format);
        }

        private static void ThrowIfInvalidFormat(string name, bool withUnits, string format)
        {
            if (!Validator.IsValidFormatString(format))
                throw Exceptions.InvalidFormatString(format);

            // Group separators and currency signs
            if (name == StringCalculator.Js && !withUnits && (format[0] is 'N' or 'n' or 'C' or 'c' || format.Contains(',')))
                throw Exceptions.JsFormatNeedsUnits(format);
        }

        private static bool IsTrue(string s) => s.Trim().Equals("true", StringComparison.OrdinalIgnoreCase);

        private string TypeOf(string arg)
        {
            var t = arg.Trim();
            if (TryEvalTable(t, out _))
                return "table";

            if (IsText(t))
                return "string";

            try
            {
                EvalNumeric(t);
                return _parser.ResultTypeName;
            }
            catch (MathParserException)
            {
                _parser.ResetStack();
                return "undefined";
            }
        }

        // A single whole number: not rounded, and not a vector or matrix
        private int EvalIndex(string arg)
        {
            EvalNumeric(arg);
            var d = _parser.Real;
            if (_parser.ResultTypeName is "vector" or "matrix" || !double.IsFinite(d) || d != Math.Floor(d) || Math.Abs(d) > int.MaxValue)
                throw Exceptions.TableIndexNotWhole(arg.Trim());

            return (int)d;
        }

        // Numbers or vectors, flattened
        private List<int> EvalIndexes(List<string> args, int from)
        {
            var indexes = new List<int>();
            for (var i = from; i < args.Count; ++i)
            {
                EvalNumeric(args[i]);
                foreach (var d in _parser.ResultAsReals())
                    indexes.Add(double.IsNaN(d) ? 0 : (int)Math.Clamp(Math.Round(d), int.MinValue, int.MaxValue));
            }
            return indexes;
        }

        private StringTable EvalTable(string arg) =>
            TryEvalTable(arg, out var table) ? table : throw Exceptions.NotATable(arg.Trim());

        private bool IsTableShape(string expr) => StringSyntax.IsTableShape(expr, _tableNames.Contains);

        /// <summary>Evaluates a whole expression that is a table: a literal, a table function, a table name, or string$ of a vector or matrix.</summary>
        private bool TryEvalTable(string expr, out StringTable table)
        {
            table = null;
            var t = expr.Trim();
            if (t.Length == 0)
                return false;

            if (t[0] == '[')
            {
                if (StringSyntax.FindClose(t, 0, '[', ']') != t.Length - 1 || !StringSyntax.IsTableLiteral(t, IsDeclaredString))
                    return false;

                table = EvalTableLiteral(t);
                return true;
            }
            if (!StringSyntax.TryReadName(t, 0, out var start, out var k) || start != 0)
                return false;

            var name = t[..k];
            if (k == t.Length)
            {
                if (!_tableNames.Contains(name))
                    return false;

                table = (_tables.TryGetValue(name, out var existing) ? existing : throw Exceptions.UndefinedMacro(name)).Clone();
                return true;
            }
            if (t[k] != '(' || StringSyntax.FindClose(t, k) != t.Length - 1 || !StringCalculator.IsFunction(name))
                return false;

            var inner = t.Substring(k + 1, t.Length - k - 2);
            if (StringCalculator.ReturnsTable(name))
            {
                table = EvalTableCall(name, inner);
                return true;
            }
            if (name != "string$")
                return false;

            var args = SplitArguments(name, inner);
            if (IsText(args[0]))
                return false;

            var (withUnits, format) = EvalNumberOptions(name, args);
            EvalNumeric(args[0]);
            if (!_parser.ResultIsArray)
                return false;

            table = _parser.ResultAsStringTable(withUnits, format);
            return true;
        }

        private StringTable EvalTableLiteral(string t)
        {
            var rows = new List<IReadOnlyList<string>>();
            foreach (var row in StringSyntax.SplitTopLevel(t[1..^1], '|'))
            {
                var cells = new List<string>();
                foreach (var cell in StringSyntax.SplitTopLevel(row, ';'))
                    cells.Add(cell.AsSpan().IsWhiteSpace() ? string.Empty : EvalText(cell));

                rows.Add(cells);
            }
            return StringTable.FromRows(rows);
        }

        private StringTable EvalTableCall(string name, string argsText)
        {
            var args = SplitArguments(name, argsText);
            CheckArity(name, args.Count);
            switch (name)
            {
                case "table$":
                {
                    var rows = EvalIndex(args[0]);
                    var cols = EvalIndex(args[1]);
                    return rows < 1 || cols < 1 ? throw Exceptions.TableTooSmall(name) : new StringTable(rows, cols);
                }
                case "split$":
                    return StringTable.Split(EvalText(args[0]), EvalText(args[1]), args.Count > 2 ? EvalText(args[2]) : string.Empty);
                case "rowT$":
                    return EvalTable(args[0]).Row(name, EvalIndex(args[1]));
                case "colT$":
                    return EvalTable(args[0]).Col(name, EvalIndex(args[1]));
                case "extractRowsT$":
                    return EvalTable(args[0]).ExtractRows(name, EvalIndexes(args, 1));
                case "extractColsT$":
                    return EvalTable(args[0]).ExtractCols(name, EvalIndexes(args, 1));
                case "subTable$":
                    return EvalTable(args[0]).SubTable(name, EvalIndex(args[1]), EvalIndex(args[2]), EvalIndex(args[3]), EvalIndex(args[4]));
                case "transposeT$":
                    return EvalTable(args[0]).Transpose();
                default:
                {
                    var tables = new List<StringTable>(args.Count);
                    foreach (var arg in args)
                        tables.Add(EvalTable(arg));

                    return name == "augmentT$" ? StringTable.Augment(tables) : StringTable.Stack(tables);
                }
            }
        }

        // A string operand gives its text; anything else is calculated
        private string EvalText(string arg)
        {
            if (!IsText(arg))
            {
                EvalNumeric(arg);
                return _parser.ResultAsVal;
            }
            var sb = new StringBuilder();
            foreach (var part in StringSyntax.SplitTopLevel(Unwrap(arg), '+'))
            {
                var t = part.Trim();
                if (t.Length == 0)
                    continue;

                if (TryReadOperand(t, 0, out var operand) && operand.End == t.Length)
                    sb.Append(operand.Value);
                else if (t[0] == '(' && StringSyntax.FindClose(t, 0) == t.Length - 1 && IsText(t))
                    sb.Append(EvalText(t));
                else
                {
                    EvalNumeric(t);
                    sb.Append(_parser.ResultAsVal);
                }
            }
            return sb.ToString();
        }

        private void EvalNumeric(string expression)
        {
            if (HasStringMarker(expression))
                SubstituteStrings(expression, out expression);

            _parser.Parse(expression);
            _parser.Calculate();
        }

        private static int SkipSpaces(string t, int i)
        {
            while (i < t.Length && t[i] == ' ')
                ++i;

            return i;
        }

    }
}
