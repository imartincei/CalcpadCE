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
        // Check pass: a declared string is assigned a number, so the run reads other names
        private bool _stringTargetIsNumeric;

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
            _stringTargetIsNumeric = false;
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
            return HeaderUsesStrings(text) && SubstituteStrings(text, out var result) ? result : text;
        }

        // Check pass and display: a header that uses strings is shown as written
        private string HeaderHtml(ReadOnlySpan<char> header)
        {
            var text = header.ToString();
            if (HeaderUsesStrings(text) && (!_isCheck || UsesStrings(text) || FindUndeclaredString(text) is not null))
            {
                if (_isCheck)
                {
                    if (FindUndeclaredString(text) is string undeclared)
                        throw Exceptions.UndefinedMacro(undeclared);

                    CheckStringCalls(text);
                }

                return HttpUtility.HtmlEncode(text);
            }
            _parser.Parse(text);
            return _parser.ToHtml();
        }

        // The first quote that is not a string literal, or -1
        private int FindCommentStart(ReadOnlySpan<char> s, bool anyQuote)
        {
            if (!StringsActive)
                return anyQuote ? s.IndexOfAny('\'', '"') : s.IndexOf('\'');

            var literals = StringSyntax.FindLiterals(s);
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
            string name, indexArgs = null;
            int rhsStart;
            if (StringSyntax.TryReadAssignmentTarget(s, out name, out rhsStart))
            {
                if (!StringSyntax.IsStringExpression(s, rhsStart, IsDeclaredString))
                    return ParseNumericToStringName(s, lineOffset, name);
            }
            else if (!StringSyntax.TryReadElementTarget(s, out name, out indexArgs, out rhsStart) || !_declaredStrings.Contains(name))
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

                    CheckStringCalls(rhs);
                    if (isElement)
                        CheckStringCalls(indexArgs);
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
                var (start, stop) = lineOffset < 0 ? (-1, -1) : ErrorColumns(lineOffset, s, -1, -1);
                AppendError(s.ToString(), ex, _currentLine, start, stop);
            }
            return true;
        }

        // A $ name given a value that is not a string: the error, or false when nothing runs
        private bool ParseNumericToStringName(ReadOnlySpan<char> s, int lineOffset, string name)
        {
            if (_declaredStrings.Contains(name) || !_isCheck && !(_calculate && IsEnabled()))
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
            if (isTable && _isVisible && _isVal != -1 && _htmlLines < MaxHtmlLines)
            {
                ++_htmlLines;
                var id = _isVal != 1 ? HtmlId : string.Empty;
                _sb.AppendLine($"<p{id}>{HttpUtility.HtmlEncode(name)} = {table.ToHtml()}</p>");
            }
        }

        private void AssignElement(string name, string indexArgs, string rhs)
        {
            if (!_tables.TryGetValue(name, out var table))
                throw Exceptions.NotATable(name);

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
                if (k >= t.Length || t[k] != '(')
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

        /// <summary>
        /// Replaces string function calls, string comparisons and declared names in an expression.
        /// </summary>
        /// <returns>False when the text has nothing to replace.</returns>
        private bool SubstituteStrings(string text, out string result)
        {
            result = text;
            var sb = new StringBuilder(text.Length + 16);
            var changed = false;
            for (var i = 0; i < text.Length;)
            {
                var c = text[i];
                var start = i;
                var next = i;
                if (c == '\'' || c == '"')
                {
                }
                else if (!StringSyntax.IsNameChar(c))
                {
                    sb.Append(c);
                    ++i;
                    continue;
                }
                else if (!StringSyntax.TryReadName(text, i, out start, out next))
                {
                    sb.Append(text, i, next - i);
                    i = next;
                    continue;
                }
                else
                    sb.Append(text, i, start - i);

                if (!TryReadChain(text, start, out var chain))
                    throw Exceptions.UndefinedMacro(text.Substring(start, next - start));

                changed = true;
                i = AppendChain(sb, text, chain);
            }
            if (changed)
                result = sb.ToString();

            return changed;
        }

        /// <summary>The text of a token that is only declared names, string function calls and literals joined by +.</summary>
        private bool TryGetWholeString(string token, out string text)
        {
            text = null;
            var t = token.Trim();
            if (t.Length == 0 || !StringSyntax.IsNameChar(t[0]) ||
                !TryReadChain(t, 0, out var chain) || chain[^1].End != t.Length || !HasString(chain))
                return false;

            text = Join(chain);
            return true;
        }

        /// <summary>Declared names and string function calls in text, inserted as written. Anything else stays.</summary>
        private string ExpandStringsInText(string text)
        {
            if (text.IndexOf('$') < 0)
                return text;

            var sb = new StringBuilder(text.Length + 16);
            var changed = false;
            for (var i = 0; i < text.Length;)
            {
                if (!StringSyntax.IsNameChar(text[i]))
                {
                    sb.Append(text[i++]);
                    continue;
                }
                if (!StringSyntax.TryReadName(text, i, out var start, out var k))
                {
                    sb.Append(text, i, k - i);
                    i = k;
                    continue;
                }
                sb.Append(text, i, start - i);
                var name = text.Substring(start, k - start);
                int close;
                if (StringCalculator.IsFunction(name) && k < text.Length && text[k] == '(' && (close = StringSyntax.FindClose(text, k)) >= 0)
                {
                    sb.Append(EvalCall(name, text.Substring(k + 1, close - k - 1)));
                    changed = true;
                    i = close + 1;
                }
                else if (_tableNames.Contains(name))
                {
                    if (k >= text.Length || text[k] != '(' || (close = StringSyntax.FindClose(text, k)) < 0)
                        throw Exceptions.TableUsedAsString(name);

                    sb.Append(ReadElement(name, text.Substring(k + 1, close - k - 1)));
                    changed = true;
                    i = close + 1;
                }
                else if (_strings.TryGetValue(name, out var value))
                {
                    sb.Append(value);
                    changed = true;
                    i = k;
                }
                else
                {
                    sb.Append(name);
                    i = k;
                }
            }
            return changed ? sb.ToString() : text;
        }

        private string ExpandText(string text)
        {
            if (!StringsActive || !_calculate || _isCheck || text.IndexOf('$') < 0)
                return text;

            try
            {
                return ExpandStringsInText(text);
            }
            catch (MathParserException ex)
            {
                _parser.ResetStack();
                RecordError(_currentLine, ex.Message, Debug, ex.Code, ex.Kind);
                return $"<span class=\"err\"{Id(_currentLine)}>{FormatError(HttpUtility.HtmlEncode(text.Trim()), ex.Message, _currentLine)}</span>";
            }
        }

        private string EvalCall(string name, string argsText)
        {
            var args = argsText.AsSpan().IsWhiteSpace() ? [] : StringSyntax.SplitTopLevel(argsText, ';');
            CheckArity(name, args.Count);
            if (StringCalculator.ReturnsTable(name))
                throw Exceptions.TableUsedAsString($"{name}({argsText})");

            switch (name)
            {
                case "join$":
                    return EvalTable(args[0]).Join(args.Count > 1 ? EvalText(args[1]) : string.Empty, args.Count > 2 ? EvalText(args[2]) : string.Empty);
                case "rowToStringArray$":
                    return EvalTable(args[0]).RowToJson(name, EvalIndex(args[1]));
                case "colToStringArray$":
                    return EvalTable(args[0]).ColToJson(name, EvalIndex(args[1]));
                case "tableToStringArray$":
                    return EvalTable(args[0]).ToJson();
                case "val$" when TryEvalTable(args[0], out var valTable):
                    return valTable.ToMatrixLiteral(args.Count == 2 && IsTrue(EvalText(args[1])));
                case "string$":
                {
                    var withUnits = args.Count == 2 && IsTrue(EvalText(args[1]));
                    if (IsStringTyped(args[0]))
                        return EvalText(args[0]);

                    EvalNumeric(args[0]);
                    if (_parser.ResultIsArray)
                        throw Exceptions.TableUsedAsString($"{name}({argsText})");

                    return withUnits ? _parser.ResultAsValWithUnits : _parser.ResultAsVal;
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

        private static void CheckArity(string name, int count)
        {
            if (StringCalculator.TryGetArity(name, out var min, out var max) && (count < min || count > max))
                throw Exceptions.StringFunctionArguments();
        }

        private static bool IsTrue(string s) => s.Trim().Equals("true", StringComparison.OrdinalIgnoreCase);

        private string TypeOf(string arg)
        {
            var t = arg.Trim();
            if (TryEvalTable(t, out _))
                return "table";

            if (IsStringTyped(t))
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

            var args = inner.AsSpan().IsWhiteSpace() ? [] : StringSyntax.SplitTopLevel(inner, ';');
            if (args.Count is < 1 or > 2 || IsStringTyped(args[0]))
                return false;

            EvalNumeric(args[0]);
            if (!_parser.ResultIsArray)
                return false;

            table = _parser.ResultAsStringTable(args.Count == 2 && IsTrue(EvalText(args[1])));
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
            var args = argsText.AsSpan().IsWhiteSpace() ? [] : StringSyntax.SplitTopLevel(argsText, ';');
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

        // A literal, declared name or string-returning call as any part of a concatenation
        private bool IsStringTyped(string arg)
        {
            foreach (var part in StringSyntax.SplitTopLevel(arg, '+'))
            {
                var t = part.Trim();
                if (t.Length > 0 && (t[0] == '\'' || t[0] == '"' || TryReadOperand(t, 0, out var o) && o.End == t.Length && o.IsString))
                    return true;
            }
            return false;
        }

        // A string operand gives its text; anything else is calculated
        private string EvalText(string arg)
        {
            if (!StringSyntax.IsStringExpression(arg, 0, IsDeclaredString))
            {
                EvalNumeric(arg);
                return _parser.ResultAsVal;
            }
            var sb = new StringBuilder();
            foreach (var part in StringSyntax.SplitTopLevel(arg, '+'))
            {
                var t = part.Trim();
                if (t.Length == 0)
                    continue;

                if (TryReadOperand(t, 0, out var operand) && operand.End == t.Length)
                    sb.Append(operand.Value);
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
                    CheckArity(name, inner.AsSpan().IsWhiteSpace() ? 0 : StringSyntax.SplitTopLevel(inner, ';').Count);
                    CheckStringCalls(inner);
                    i = close + 1;
                }
                else
                    ++i;
            }
        }

        // Check pass: an expression token that uses strings cannot be parsed without values
        // Returns a stub definition for the math parser when the token defines a function, otherwise null
        private string CheckStringToken(string text)
        {
            CheckStringCalls(text);
            if (StringSyntax.TryReadAssignmentTarget(text, out var target, out _))
            {
                if (_declaredStrings.Contains(target))
                    _stringTargetIsNumeric = true;

                return null;
            }
            var eq = IndexOfTopLevelAssignment(text);
            if (eq < 1)
                return null;

            var lhs = text.AsSpan(0, eq).Trim();
            if (IsPlainName(lhs))
                _checkDefined.Add(lhs.ToString());
            else if (lhs.EndsWith(")") && lhs.IndexOf('(') > 0 && IsPlainName(lhs[..lhs.IndexOf('(')]) && !HasStringMarker(lhs))
                return lhs.ToString() + " = 0";

            return null;
        }

        private static bool IsPlainName(ReadOnlySpan<char> s)
        {
            if (s.IsEmpty || !StringSyntax.IsNameStart(s[0]))
                return false;

            foreach (var c in s)
                if (!StringSyntax.IsNameChar(c))
                    return false;

            return true;
        }

        private static int IndexOfTopLevelAssignment(string t)
        {
            var depth = 0;
            for (var i = 0; i < t.Length; ++i)
            {
                var c = t[i];
                if (c == '\'' || c == '"')
                {
                    var end = StringSyntax.LiteralEnd(t, i);
                    if (end < 0)
                        return -1;

                    i = end - 1;
                }
                else if (c is '(' or '[' or '{')
                    ++depth;
                else if (c is ')' or ']' or '}')
                    --depth;
                else if (c == '=' && depth == 0)
                {
                    if (i + 1 < t.Length && t[i + 1] == '=')
                        ++i;
                    else if (i == 0 || t[i - 1] is not ('!' or '<' or '>'))
                        return i;
                }
            }
            return -1;
        }
    }
}
