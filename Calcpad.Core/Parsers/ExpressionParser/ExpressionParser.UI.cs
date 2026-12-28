using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Web;

namespace Calcpad.Core
{
    public partial class ExpressionParser
    {
        private sealed class UiPropertyMetadata
        {
            public string Type { get; init; }
            public string Style { get; init; }
            public string ReportStyle { get; init; }
            public string VariableName { get; init; }
            public string DataValues { get; set; }
            /// <summary>Unit of each cell, kept out of the values when the grid edits numbers only.</summary>
            public string[][] CellUnits { get; set; }
            /// <summary>Right hand side as written, for controls that edit the expression itself.</summary>
            public string SourceValue { get; set; }
            public string DeclarationKey { get; init; }

            public string Key { get; init; }
            public bool KeepsUnits { get; init; }
            public bool AllowsExpression { get; init; }
            public int Rows { get; set; }
            public int Columns { get; set; }
            public bool HasDeclaredShape { get; init; }
            public string[] ColumnHeaders { get; init; }
            public string[] RowHeaders { get; init; }
            public string Width { get; init; }
            public int? RowHeaderWidth { get; init; }
            public int[] ColumnWidths { get; init; }
            public string[] Keys { get; init; }
            public string[] Values { get; init; }
            public bool IsString { get; init; }
        }

        public bool EnableUi { get; set; }
        public Dictionary<string, string> UiOverrides { get; set; }
        private List<UiPropertyMetadata> _lineUiControls;
        /// <summary>Error of a control that was still rendered, flushed once its line's paragraph closes.</summary>
        private string _pendingUiError;
        private bool _hasStringTable;
        private int _uiTakeIndex;
        private int _uiSkipChars;
        private readonly Dictionary<string, int> _uiVarCounts = [];
        private readonly Dictionary<(string Name, int Line, int Occurrence), int> _uiDeclarationIndex = [];
        private readonly Dictionary<string, int> _uiLineOccurrences = [];
        private bool HasUiControls => _lineUiControls is { Count: > 0 };
        private const string UiKeyword = "#UI";
        private const char ThinSpace = '\u2009'; // MathParser separates a value from its unit with this

        private KeywordResult ParseKeywordUi(ReadOnlySpan<char> s)
        {
            ResetUiState();
            // A skipped line is neither checked nor run
            if (_calculate && !(_condition.IsSatisfied && (_loops.Count == 0 || !_loops.Peek().IsBroken)))
            {
                if (StringsActive && StringSyntax.TryReadUiTarget(s, out var skippedName, out _))
                    _declaredStrings.Add(skippedName);

                _uiSkipChars = s.Length;
                return KeywordResult.None;
            }
            var cursor = UiKeyword.Length;
            while (cursor < s.Length && s[cursor] == ' ')
                ++cursor;

            var properties = new UiDto();
            int jsonStart = cursor, jsonEnd = cursor;
            if (cursor < s.Length && s[cursor] == '{')
            {
                var braceEnd = s.IndexOf('}');
                if (braceEnd < 0)
                {
                    UiError(s, Messages.Improper_format_for_UI_keyword_Missing_closing_brace, cursor, s.Length);
                    _uiSkipChars = s.Length;
                    return KeywordResult.None;
                }
                jsonEnd = braceEnd + 1;
                var json = s[cursor..jsonEnd].ToString();
                if (_isCheck)
                {
                    var (from, to) = KeywordColumns(jsonStart, jsonEnd);
                    foreach (var key in UiDto.UnknownKeys(json))
                        RecordWarning(string.Format(Messages.Unrecognized_UI_property_0, key), "CPD-3415", from, to);
                }
                try
                {
                    properties = UiDto.Parse(json) ?? new UiDto();
                }
                catch (JsonException)
                {
                    UiError(s, IsJson(s[cursor..jsonEnd]) ? Messages.A_UI_value_has_the_wrong_type : string.Format(Messages.Invalid_JSON_in_0, UiKeyword), jsonStart, jsonEnd);
                    _uiSkipChars = SkipSpaces(s, jsonEnd);
                    return KeywordResult.None;
                }
                _uiSkipChars = SkipSpaces(s, jsonEnd);
            }
            else
                _uiSkipChars = cursor;

            var errors = properties.Validate();
            if (errors.Count > 0)
            {
                foreach (var error in errors)
                    UiError(s, error.Message, jsonStart, jsonEnd);

                return KeywordResult.None;
            }

            int uiRows = properties.Rows ?? 0, uiColumns = properties.Columns ?? 0;
            var hasDeclaredShape = uiRows > 0 && uiColumns > 0;
            if (StringSyntax.TryReadAssignmentTarget(s[_uiSkipChars..], out var stringName, out var rhsOffset))
                return ParseUiString(s, properties, stringName, _uiSkipChars + rhsOffset);

            if (StringsActive && StringSyntax.TryReadMissingDollar(s[_uiSkipChars..], out var from0, out var to0))
            {
                var name = s[(_uiSkipChars + from0)..(_uiSkipChars + to0)].ToString();
                if (_isCheck)
                    _checkDefined.Add(name);

                var (from, to) = KeywordColumns(_uiSkipChars + from0, _uiSkipChars + to0);
                AppendError(s.ToString(), Exceptions.StringNameNeedsDollar(name), _currentLine, from, to);
                return KeywordResult.Continue;
            }

            _lineUiControls = [];
            foreach (var assignment in UiSyntax.EnumerateAssignments(s[_uiSkipChars..]))
            {
                if (properties.IsStringMode)
                {
                    UiError(s, string.Format(Messages.The_UI_mode_0_does_not_match_the_name_1, properties.Mode, assignment.Name), _uiSkipChars, s.Length);
                    _lineUiControls = null;
                    return KeywordResult.None;
                }
                var type = UiSyntax.ResolveType(properties.Type, assignment.Rhs);
                if (!UiSyntax.IsValue(assignment.Rhs, type, properties.AllowsExpression))
                {
                    UiError(s, Messages.UI_expressions_require_allowExpression, _uiSkipChars, s.Length);
                    return KeywordResult.None;
                }
                if (UiSyntax.TypeMismatch(properties.Type, assignment.Rhs, properties.AllowsExpression) is { } mismatch)
                {
                    UiError(s, mismatch, _uiSkipChars, s.Length);
                    return KeywordResult.None;
                }
                var typeErrors = properties.ValidateResolvedType(type);
                if (typeErrors.Count > 0)
                {
                    foreach (var error in typeErrors)
                        UiError(s, error.Message, _uiSkipChars, s.Length);

                    return KeywordResult.None;
                }

                int rows = uiRows, columns = uiColumns;
                if (type == "datagrid" && !hasDeclaredShape)
                {
                    if (assignment.Rhs.Length > 1 && assignment.Rhs[0] == '[' && assignment.Rhs[^1] == ']')
                        AutoDetectGridSize(assignment.Rhs, ref rows, ref columns);
                    else
                        AutoDetectGridSizeFromFunction(assignment.Rhs, ref rows, ref columns);
                }
                if (type == "datagrid")
                {
                    try
                    {
                        CheckGridSize(rows, columns);
                    }
                    catch (MathParserException ex)
                    {
                        var (from, to) = hasDeclaredShape ? (jsonStart, jsonEnd) : (_uiSkipChars, s.Length);
                        (from, to) = from < to ? KeywordColumns(from, to) : KeywordColumns(0, s.Length);
                        AppendError(s.ToString(), ex, _currentLine, from, to);
                        _lineUiControls = null;
                        return KeywordResult.None;
                    }
                }

                var (declarationKey, key) = GetUiKey(assignment.Name);
                _lineUiControls.Add(new UiPropertyMetadata
                {
                    Type = type,
                    Style = properties.Style,
                    ReportStyle = properties.ReportStyle,
                    VariableName = assignment.Name,
                    SourceValue = assignment.Rhs,
                    DeclarationKey = declarationKey,
                    Key = key,
                    KeepsUnits = properties.KeepsUnits,
                    AllowsExpression = properties.AllowsExpression,
                    Rows = rows,
                    Columns = columns,
                    HasDeclaredShape = hasDeclaredShape,
                    ColumnHeaders = properties.ColumnHeaders,
                    RowHeaders = properties.RowHeaders,
                    Width = properties.GetWidth(),
                    RowHeaderWidth = properties.RowHeaderWidth,
                    ColumnWidths = properties.ColumnWidths,
                    Keys = properties.Keys,
                    Values = properties.Values
                });
            }
            if (_lineUiControls.Count == 0)
            {
                _lineUiControls = null;
                UiError(s, Messages.The_UI_keyword_requires_a_variable_assignment, _uiSkipChars, s.Length);
            }
            return KeywordResult.None;
        }

        private KeywordResult ParseUiString(ReadOnlySpan<char> s, UiDto properties, string name, int rhsStart)
        {
            _declaredStrings.Add(name);
            if (_isCheck)
                _checkDefined.Add(name);

            var end = StringSyntax.ReadStringExpression(s, rhsStart, IsDeclaredString, out _, out _);
            var rest = s[end..].TrimStart();
            var rhs = s[rhsStart..end].Trim().ToString();
            var type = properties.Type ?? (IsTableShape(rhs) ? "datagrid" : "entry");
            var isGrid = type == "datagrid";
            string error = null;
            if (properties.IsNumberMode)
                error = string.Format(Messages.The_UI_mode_0_does_not_match_the_name_1, properties.Mode, name);
            else if (!StringsActive)
                error = string.Format(Messages.Invalid_variable_name_0, name);

            if (error is null && (rest.Length > 0 && rest[0] != '\'' && rest[0] != '"' || StringSyntax.SplitTopLevel(s[rhsStart..end].ToString(), ';').Count > 1))
                error = Messages.A_UI_string_must_be_the_only_assignment_on_its_line;
            else if (error is null && isGrid && !IsTableShape(rhs) && !rhs.StartsWith("string$(", StringComparison.Ordinal))
                error = string.Format(Messages.The_UI_value_of_0_must_be_a_table, name);
            else if (error is null && rhs.Length > 0 && (!StringSyntax.IsStringExpression(rhs, 0, IsDeclaredString) || !isGrid && IsTableShape(rhs)))
                error = string.Format(Messages.The_UI_value_of_0_must_be_a_string, name);

            if (error is not null)
            {
                UiError(s, error, _uiSkipChars, s.Length);
                return KeywordResult.Continue;
            }
            var typeErrors = properties.ValidateResolvedType(type);
            if (typeErrors.Count > 0)
            {
                foreach (var e in typeErrors)
                    UiError(s, e.Message, _uiSkipChars, s.Length);

                return KeywordResult.Continue;
            }
            var (declarationKey, key) = GetUiKey(name);
            var ui = new UiPropertyMetadata
            {
                Type = type,
                Style = properties.Style,
                ReportStyle = properties.ReportStyle,
                VariableName = name,
                SourceValue = rhs,
                DeclarationKey = declarationKey,
                Key = key,
                KeepsUnits = true,
                Keys = properties.Keys,
                Values = properties.Values,
                Rows = properties.Rows ?? 0,
                Columns = properties.Columns ?? 0,
                ColumnHeaders = properties.ColumnHeaders,
                RowHeaders = properties.RowHeaders,
                Width = properties.GetWidth(),
                RowHeaderWidth = properties.RowHeaderWidth,
                ColumnWidths = properties.ColumnWidths,
                IsString = true
            };
            if (isGrid)
            {
                ParseUiTable(s, ui, rhs);
                return KeywordResult.Continue;
            }
            var literal = rhs.Length == 0 ? "''" : rhs;
            if (TryGetUiOverride(ui, out var value))
            {
                value ??= string.Empty;
                literal = QuoteLiteral(value);
            }

            var line = $"{name} = {literal}";
            if (_isCheck || _calculate)
                ParseStringAssignment(line, -1);
            else
                _declaredStrings.Add(name);

            // Default and entered value are normalized alike
            if (type == "checkbox" && !_isCheck && _calculate && _strings.TryGetValue(name, out var state))
                SetString(name, IsChecked(state) ? "true" : "false");

            if (!_isCheck && _calculate && _tableNames.Contains(name))
            {
                UiError(s, string.Format(Messages.The_UI_value_of_0_must_be_a_string, name), _uiSkipChars, s.Length);
                return KeywordResult.Continue;
            }
            if (!ShowsUiString())
                return KeywordResult.Continue;

            var shown = _calculate && _strings.TryGetValue(name, out var current) ? current
                : StringSyntax.LiteralEnd(literal, 0) == literal.Length && literal[0] is '\'' or '"' ? StringSyntax.Unescape(literal)
                : literal;
            ++_htmlLines;
            _sb.AppendLine(BuildUiStringLine(ui, shown));
            return KeywordResult.Continue;
        }

        private bool ShowsUiString() =>
            !_isCheck && EnableUi && _isVisible && _isVal != 1 && _htmlLines < MaxHtmlLines && IsEnabled();

        // The default is evaluated first, as its size is also the size of an entered table
        private void ParseUiTable(ReadOnlySpan<char> s, UiPropertyMetadata ui, string rhs)
        {
            var name = ui.VariableName;
            if (!FitsGridSize(s, ui.Rows, ui.Columns))
            {
                DeclareText(name, true);
                return;
            }
            StringTable table;
            if (_isCheck || _calculate)
            {
                _tables.TryGetValue(name, out var previous);
                ParseStringAssignment($"{name} = {rhs}", -1);
                if (_isCheck)
                {
                    _tableNames.Add(name);
                    return;
                }
                if (!_tables.TryGetValue(name, out table))
                {
                    if (_strings.ContainsKey(name))
                        UiError(s, string.Format(Messages.The_UI_value_of_0_must_be_a_table, name), _uiSkipChars, s.Length);

                    return;
                }
                if (ReferenceEquals(table, previous))
                    return;
            }
            else
            {
                DeclareText(name, true);
                if (!StringSyntax.TryReadPlainTable(rhs, out table))
                    table = new StringTable(1, 1);
            }
            var rows = ui.Rows > 0 ? ui.Rows : table.RowCount;
            var columns = ui.Columns > 0 ? ui.Columns : table.ColCount;
            if (!FitsGridSize(s, rows, columns))
                return;

            if (TryGetUiOverride(ui, out var value) && StringSyntax.TryReadPlainTable(value, out var entered))
                table = entered;

            if (table.RowCount != rows || table.ColCount != columns)
                table = table.Resize(rows, columns);

            if (_calculate)
                SetTable(name, table);

            if (!ShowsUiString())
                return;

            ui.Rows = rows;
            ui.Columns = columns;
            ui.DataValues = JsonSerializer.Serialize(table.Rows());
            ++_htmlLines;
            _sb.AppendLine($"<p{HtmlId}{GetUiAttributes(ui)}></p>");
            _sb.AppendLine(BuildUiDatagrid(ui));
        }

        private bool FitsGridSize(ReadOnlySpan<char> s, int rows, int columns)
        {
            try
            {
                CheckGridSize(rows, columns);
                return true;
            }
            catch (MathParserException ex)
            {
                var (from, to) = KeywordColumns(0, s.Length);
                AppendError(s.ToString(), ex, _currentLine, from, to);
                return false;
            }
        }

        private static bool IsChecked(string value) =>
            value.Trim() is "1" || value.Trim().Equals("true", StringComparison.OrdinalIgnoreCase);

        // A value is quoted so that it can never end the literal early
        private static string QuoteLiteral(string value) => $"'{value.Replace("'", "''")}'";

        private string BuildUiStringLine(UiPropertyMetadata ui, string value)
        {
            var name = HttpUtility.HtmlEncode(ui.VariableName);
            bool isValue(string option) => option == value;
            var control = ui.Type switch
            {
                "dropdown" => BuildUiDropdown(ui, isValue),
                "radio" => BuildUiRadio(ui, isValue),
                "checkbox" => BuildUiCheckbox(ui, IsChecked(value) ? "1" : "0"),
                _ => BuildUiEntry(ui, value)
            };
            return $"<p{HtmlId}{GetUiAttributes(ui)}>{name} = <span class=\"eq\">{control}</span></p>";
        }

        private static bool IsJson(ReadOnlySpan<char> s)
        {
            try
            {
                using var _ = JsonDocument.Parse(s.ToString());
                return true;
            }
            catch (JsonException)
            {
                return false;
            }
        }

        // An empty span, as with nothing after #UI, covers the whole directive
        private void UiError(ReadOnlySpan<char> s, string message, int from, int to)
        {
            var (start, end) = from < to ? KeywordColumns(from, to) : KeywordColumns(0, s.Length);
            AppendError(s.ToString(), message, _currentLine, "CPD-3415", CalcpadErrorKind.Syntax, start, end);
        }

        private UiPropertyMetadata TakeUiControl(string expression)
        {
            if (!HasUiControls)
                return null;

            var eqIndex = IndexOfAssignment(expression);
            if (eqIndex < 1)
                return null;

            var name = ExtractVariableName(expression.AsSpan(0, eqIndex));
            for (var i = _uiTakeIndex; i < _lineUiControls.Count; ++i)
            {
                if (_lineUiControls[i].VariableName != name)
                    continue;

                _uiTakeIndex = i + 1;
                return _lineUiControls[i];
            }
            return null;
        }

        private (string DeclarationKey, string Key) GetUiKey(string varName)
        {
            var occurrence = _uiLineOccurrences.GetValueOrDefault(varName);
            _uiLineOccurrences[varName] = occurrence + 1;
            var id = (varName, _currentLine, occurrence);
            if (!_uiDeclarationIndex.TryGetValue(id, out var ordinal))
            {
                ordinal = _uiVarCounts.GetValueOrDefault(varName) + 1;
                _uiVarCounts[varName] = ordinal;
                _uiDeclarationIndex[id] = ordinal;
            }
            var declarationKey = $"{varName}:{ordinal}";
            if (_loops.Count == 0)
                return (declarationKey, declarationKey);

            var passes = new int[_loops.Count];
            var i = _loops.Count;
            foreach (var loop in _loops) // enumerates innermost first
                passes[--i] = loop.Pass;

            return (declarationKey, $"{declarationKey}:{string.Join('.', passes)}");
        }

        private static int IndexOfAssignment(ReadOnlySpan<char> s)
        {
            // Segments are the consumed prefix each time, so their lengths sum to the offset.
            var offset = 0;
            foreach (var segment in s.EnumerateComments())
            {
                if (UiSyntax.IsCode(segment))
                {
                    var i = segment.IndexOf('=');
                    if (i >= 0)
                        return offset + i;
                }
                offset += segment.Length;
            }
            return -1;
        }

        private static string ExtractVariableName(ReadOnlySpan<char> lhs)
        {
            var sb = new StringBuilder();
            foreach (var segment in lhs.EnumerateComments())
            {
                if (UiSyntax.IsCode(segment))
                    sb.Append(segment);
            }
            return sb.ToString().Trim();
        }

        private static int SkipSpaces(ReadOnlySpan<char> s, int start)
        {
            while (start < s.Length && s[start] == ' ')
                ++start;
            return start;
        }

        private static void CheckGridSize(int rows, int columns)
        {
            if ((long)rows * columns > UiDto.MaxSize)
                throw Exceptions.DatagridSizeLimit();
        }

        private static void AutoDetectGridSize(ReadOnlySpan<char> rhs, ref int rows, ref int columns)
        {
            var bracketStart = rhs.IndexOf('[');
            var bracketEnd = rhs.LastIndexOf(']');
            if (bracketStart < 0 || bracketEnd <= bracketStart)
                return;

            var content = rhs[(bracketStart + 1)..bracketEnd];
            var pipeIndex = content.IndexOf('|');
            var firstRow = pipeIndex < 0 ? content : content[..pipeIndex];
            if (rows == 0)
                rows = pipeIndex < 0 ? 1 : content.Count('|') + 1;
            if (columns == 0)
                columns = firstRow.Count(';') + 1;
        }

        private static void AutoDetectGridSizeFromFunction(ReadOnlySpan<char> rhs, ref int rows, ref int columns)
        {
            var parenStart = rhs.IndexOf('(');
            var parenEnd = rhs.LastIndexOf(')');
            if (parenStart < 0 || parenEnd <= parenStart)
                return;

            var args = rhs[(parenStart + 1)..parenEnd].Trim();
            if (UiSyntax.StartsWithFunction(rhs, "vector"))
            {
                if (int.TryParse(args, out var n) && n > 0)
                {
                    if (rows == 0) rows = 1;
                    if (columns == 0) columns = n;
                }
                return;
            }
            var semicolon = args.IndexOf(';');
            if (semicolon > 0 &&
                int.TryParse(args[..semicolon].Trim(), out var m) && m > 0 &&
                int.TryParse(args[(semicolon + 1)..].Trim(), out var k) && k > 0)
            {
                if (rows == 0) rows = m;
                if (columns == 0) columns = k;
            }
        }

        private void ResolveDatagridShape(UiPropertyMetadata ui)
        {
            if (ui.Rows > 0 && ui.Columns > 0)
            {
                CheckGridSize(ui.Rows, ui.Columns);
                return;
            }

            var (rows, columns) = _parser.GetVariableShape(ui.VariableName);
            if (ui.Rows == 0)
                ui.Rows = rows;

            if (ui.Columns == 0)
                ui.Columns = columns;

            CheckGridSize(ui.Rows, ui.Columns);
        }

        private void ResolveShapeFromSizingCall(UiPropertyMetadata ui, string expression)
        {
            if (ui.Rows > 0 && ui.Columns > 0 || !_calculate || _isVal < 0)
                return;

            var eqIndex = IndexOfAssignment(expression);
            if (eqIndex < 0)
                return;

            var rhs = expression.AsSpan(eqIndex + 1).Trim();
            var isVector = UiSyntax.StartsWithFunction(rhs, "vector");
            if (!isVector && !UiSyntax.StartsWithFunction(rhs, "matrix"))
                return;

            var parenStart = rhs.IndexOf('(');
            var parenEnd = rhs.LastIndexOf(')');
            if (parenStart < 0 || parenEnd <= parenStart)
                return;

            var args = rhs[(parenStart + 1)..parenEnd];
            if (isVector)
            {
                var n = EvaluateCount(args);
                if (n > 0)
                {
                    if (ui.Rows == 0)
                        ui.Rows = 1;

                    if (ui.Columns == 0)
                        ui.Columns = n;

                    CheckGridSize(ui.Rows, ui.Columns);
                }
                return;
            }
            var separator = IndexOfArgumentSeparator(args);
            if (separator < 0)
                return;

            var m = EvaluateCount(args[..separator]);
            var k = EvaluateCount(args[(separator + 1)..]);
            if (m > 0 && k > 0)
            {
                if (ui.Rows == 0)
                    ui.Rows = m;

                if (ui.Columns == 0)
                    ui.Columns = k;

                CheckGridSize(ui.Rows, ui.Columns);
            }
        }

        private static int IndexOfArgumentSeparator(ReadOnlySpan<char> args)
        {
            var depth = 0;
            for (var i = 0; i < args.Length; ++i)
            {
                var c = args[i];
                if (c is '(' or '[' or '{')
                    ++depth;
                else if (c is ')' or ']' or '}')
                    --depth;
                else if (c == ';' && depth == 0)
                    return i;
            }
            return -1;
        }

        private int EvaluateCount(ReadOnlySpan<char> expression)
        {
            try
            {
                _parser.Parse(expression, false);
                _parser.Calculate(false);
                var n = Math.Round(_parser.Real);
                return n > 0 && n < int.MaxValue ? (int)n : 0;
            }
            catch (MathParserException)
            {
                _parser.ResetStack();
                return 0;
            }
        }

        private string PrepareUiExpression(UiPropertyMetadata ui, string expression)
        {
            var isDatagrid = ui.Type == "datagrid";
            if (isDatagrid && EnableUi)
                expression = ResizeDatagridMatrixToFit(ui, expression);

            if (TryGetUiOverride(ui, out var value))
            {
                if (isDatagrid)
                {
                    ResolveShapeFromSizingCall(ui, expression);
                    if (ui.Rows > 0 && ui.Columns > 0)
                        value = ReshapeMatrixLiteral(value, ui.Rows, ui.Columns);
                }
                var overridden = ApplyUiOverride(ui, expression, value);
                if (overridden is not null)
                    expression = overridden;
            }

            if (isDatagrid)
                CaptureDatagridValues(ui, expression);
            else
                CaptureSourceValue(ui, expression);

            return expression;
        }

        private static string ResizeDatagridMatrixToFit(UiPropertyMetadata ui, string expression) =>
            ui.HasDeclaredShape ? ReshapeMatrixLiteral(expression, ui.Rows, ui.Columns) : expression;

        private static string ReshapeMatrixLiteral(string s, int rows, int columns)
        {
            var bracketStart = s.IndexOf('[');
            var bracketEnd = s.LastIndexOf(']');
            if (bracketStart < 0 || bracketEnd <= bracketStart)
                return s;

            var cells = SplitMatrixLiteral(s[(bracketStart + 1)..bracketEnd]);
            var pad = "0" + UnitOfFirstCell(cells);
            var sb = new StringBuilder();
            for (var r = 0; r < rows; ++r)
            {
                if (r > 0)
                    sb.Append(" | ");

                for (var c = 0; c < columns; ++c)
                {
                    if (c > 0)
                        sb.Append("; ");

                    var value = r < cells.Count && c < cells[r].Length ? cells[r][c] : string.Empty;
                    sb.Append(value.Length == 0 ? pad : value);
                }
            }
            return string.Concat(s.AsSpan(0, bracketStart + 1), sb.ToString(), s.AsSpan(bracketEnd));
        }

        /// <summary>Unit suffix of the first cell that has one, so padding does not mix a bare zero in.</summary>
        private static string UnitOfFirstCell(List<string[]> cells)
        {
            foreach (var row in cells)
                foreach (var cell in row)
                {
                    var unit = SplitCell(cell).Unit;
                    if (unit.Length > 0)
                        return unit;
                }
            return string.Empty;
        }

        /// <summary>Splits the numeric prefix of a cell from the unit written after it.</summary>
        private static (string Value, string Unit) SplitCell(string cell)
        {
            var i = 0;
            // '−' is the minus the controls accept alongside the ASCII one.
            while (i < cell.Length && (char.IsAsciiDigit(cell[i]) || cell[i] is '.' or '-' or '+' or '−'))
                ++i;

            return i == 0 ? (cell, string.Empty) : (cell[..i], cell[i..]);
        }

        private static List<string[]> SplitMatrixLiteral(string content)
        {
            var rows = new List<string[]>();
            foreach (var row in content.Split('|'))
            {
                var cells = row.Split(';');
                for (var i = 0; i < cells.Length; ++i)
                    cells[i] = cells[i].Trim();

                rows.Add(cells);
            }
            return rows;
        }

        /// <summary>Reads the cells out of the literal the line was written or overridden with.</summary>
        private static void CaptureDatagridValues(UiPropertyMetadata ui, string expression)
        {
            var eqIndex = IndexOfAssignment(expression);
            if (eqIndex < 0)
                return;

            var rhs = expression[(eqIndex + 1)..].Trim();
            var bracketStart = rhs.IndexOf('[');
            var bracketEnd = rhs.LastIndexOf(']');
            if (bracketStart < 0 || bracketEnd <= bracketStart)
                return;

            var cells = SplitMatrixLiteral(rhs[(bracketStart + 1)..bracketEnd].Replace(" ", ""));
            SetDatagridCells(ui, [.. cells], null);
        }

        /// <summary>The grid's cells, with each unit kept aside when it edits numbers only.</summary>
        private static void SetDatagridCells(UiPropertyMetadata ui, string[][] values, string[][] units)
        {
            for (var r = 0; r < values.Length; ++r)
                for (var c = 0; c < values[r].Length; ++c)
                {
                    if (!ui.KeepsUnits)
                    {
                        values[r][c] += units?[r][c];
                        continue;
                    }
                    var (value, unit) = SplitCell(values[r][c]);
                    values[r][c] = value;
                    if (unit.Length > 0)
                    {
                        units ??= NewUnits(values);
                        units[r][c] = unit;
                    }
                }

            ui.CellUnits = ui.KeepsUnits ? units : null;
            ui.DataValues = string.Join("|", values.Select(row => string.Join(";", row)));
        }

        private static string[][] NewUnits(string[][] values)
        {
            var units = new string[values.Length][];
            for (var r = 0; r < values.Length; ++r)
                units[r] = [.. Enumerable.Repeat(string.Empty, values[r].Length)];

            return units;
        }

        private static void CaptureSourceValue(UiPropertyMetadata ui, string expression)
        {
            var eqIndex = IndexOfAssignment(expression);
            if (eqIndex >= 0)
                ui.SourceValue = expression[(eqIndex + 1)..].Trim();
        }

        /// <summary>Fills a grid with no literal to read from, falling back to zeros.</summary>
        private void ResolveDatagridValues(UiPropertyMetadata ui)
        {
            if (ui.DataValues is not null)
                return;

            var grid = _calculate ? _parser.GetUiGridValues(ui.VariableName, ui.Rows, ui.Columns) : null;
            if (grid is not ({ } values, { } units))
            {
                var zeros = string.Join(";", Enumerable.Repeat("0", ui.Columns));
                ui.DataValues = string.Join("|", Enumerable.Repeat(zeros, ui.Rows));
                return;
            }
            SetDatagridCells(ui, values, units);
        }

        private bool TryGetUiOverride(UiPropertyMetadata ui, out string value)
        {
            value = null;
            return UiOverrides is not null &&
                (UiOverrides.TryGetValue(ui.Key, out value) ||
                UiOverrides.TryGetValue(ui.DeclarationKey, out value) ||
                UiOverrides.TryGetValue(ui.VariableName, out value));
        }

        private static string ApplyUiOverride(UiPropertyMetadata ui, string expression, string value)
        {
            var eqIndex = IndexOfAssignment(expression);
            if (eqIndex < 0)
                return null;

            var lhs = expression[..(eqIndex + 1)];
            var rhs = expression[(eqIndex + 1)..].TrimStart();
            if (ui.Type == "datagrid")
            {
                var bracketEnd = rhs.LastIndexOf(']');
                return bracketEnd < 0 || rhs.IndexOf('[') < 0 ?
                    $"{lhs} {value}" :
                    $"{lhs} {value}{rhs[(bracketEnd + 1)..]}";
            }

            // Only the default mode rewrites the number in place, leaving the unit as written.
            // A bare-number option does too, so choosing it cannot drop the declared unit.
            var isOption = ui.Type is "dropdown" or "radio";
            if (!ui.KeepsUnits || isOption && !IsBareNumber(value))
                return $"{lhs} {value}";

            var i = 0;
            while (i < rhs.Length && IsNumericChar(rhs[i]))
                ++i;

            if (i > 0)
                return $"{lhs} {value}{rhs[i..]}";

            return isOption ? $"{lhs} {value}" : null;
        }

        private static bool IsNumericChar(char c) =>
            c is >= '0' and <= '9' or '.' or '-' or '+' or 'e' or 'E';

        private static bool IsBareNumber(string s) =>
            s.Any(char.IsAsciiDigit) && s.All(c => IsNumericChar(c) || c == ' ');

        private string GetUiAttributes(UiPropertyMetadata ui)
        {
            var sb = new StringBuilder()
                .Append($" data-ui-type=\"{ui.Type}\"")
                .Append($" data-ui-line=\"{_parser.Line}\"")
                .Append($" data-ui-var=\"{HttpUtility.HtmlAttributeEncode(ui.Key)}\"");
            if (ui.IsString)
                sb.Append(" data-ui-mode=\"string\"");
            if (ui.Style is not null)
                sb.Append($" data-ui-style=\"{HttpUtility.HtmlAttributeEncode(ui.Style)}\"");
            if (ui.Type == "datagrid")
                sb.Append($" data-ui-rows=\"{ui.Rows}\" data-ui-columns=\"{ui.Columns}\"");

            return sb.ToString();
        }

        private string AddReportStyle(UiPropertyMetadata ui, string attributes)
        {
            var style = ui.ReportStyle;
            if (string.IsNullOrEmpty(style))
                return attributes;

            const string classAttr = "class=\"";
            var i = attributes.IndexOf(classAttr, StringComparison.Ordinal);
            return i < 0 ?
                $"{attributes} class=\"{HttpUtility.HtmlAttributeEncode(style)}\"" :
                attributes.Insert(i + classAttr.Length, HttpUtility.HtmlAttributeEncode(style) + " ");
        }

        private string InjectUiInput(UiPropertyMetadata ui, string equationHtml) =>
            ui.Type switch
            {
                // Matched on the unrounded result: the rendered text is rounded and localized.
                "dropdown" => ReplaceEquation(equationHtml, (_, _) => BuildUiDropdown(ui, _parser.ResultMatchesOption)),
                "radio" => ReplaceEquation(equationHtml, (_, _) => BuildUiRadio(ui, _parser.ResultMatchesOption)),
                "checkbox" => ReplaceEquation(equationHtml, (v, _) => BuildUiCheckbox(ui, v)),
                // The box holds the right hand side, so the substituted form repeats it.
                _ when ui.AllowsExpression => ReplaceRhs(equationHtml, BuildUiEntry(ui, ui.SourceValue)),
                // The unit belongs in the box, so its markup goes; the name stays.
                _ when !ui.KeepsUnits => InjectUiControl(equationHtml, false, (v, _) => BuildUiEntry(ui, StripSpaces(v) + _parser.ResultUnitsInputText)),
                _ => InjectUiControl(equationHtml, true, (v, _) => BuildUiEntry(ui, v))
            };

        /// <summary>The control for a line that did not parse: the value comes from the source.</summary>
        private string BuildUiControlFromSource(UiPropertyMetadata ui)
        {
            var value = ui.SourceValue ?? string.Empty;
            bool isSource(string option) => StripSpaces(option) == StripSpaces(value);
            return ui.Type switch
            {
                "dropdown" => BuildUiDropdown(ui, isSource),
                "radio" => BuildUiRadio(ui, isSource),
                "checkbox" => BuildUiCheckbox(ui, value),
                _ => BuildUiEntry(ui, value)
            };
        }

        private static string InjectUiControl(string equationHtml, bool keepUnit, Func<string, string, string> build)
        {
            var resultStart = ResultStart(equationHtml);
            if (resultStart < 0)
                return equationHtml;

            SplitValueAndUnit(equationHtml[resultStart..], out var value, out var unitHtml);
            return equationHtml[..resultStart] + build(value, unitHtml) + (keepUnit ? unitHtml : string.Empty);
        }

        /// <summary>Everything after the name and its '=' gives way to the control.</summary>
        private static string ReplaceRhs(string equationHtml, string control)
        {
            var i = equationHtml.IndexOf(" = ", StringComparison.Ordinal);
            return i < 0 ? control : equationHtml[..(i + 3)] + control;
        }

        private static string ReplaceEquation(string equationHtml, Func<string, string, string> build)
        {
            var resultStart = ResultStart(equationHtml);
            if (resultStart < 0)
                return equationHtml;

            SplitValueAndUnit(equationHtml[resultStart..], out var value, out var unitHtml);
            return build(value, unitHtml);
        }

        private static int ResultStart(string equationHtml)
        {
            const string assignOp = " = ";
            var lastAssign = equationHtml.LastIndexOf(assignOp, StringComparison.Ordinal);
            return lastAssign < 0 ? -1 : lastAssign + assignOp.Length;
        }

        /// <summary>Only the first match, as a browser shows the last of several.</summary>
        private static int SelectedOption(UiPropertyMetadata ui, Func<string, bool> isSelected)
        {
            for (int i = 0, len = ui.Values.Length; i < len; ++i)
                if (isSelected(ui.Values[i]))
                    return i;

            return -1;
        }

        private static string StripSpaces(string s) => s.Replace(" ", string.Empty);

        private static string UiClass(UiPropertyMetadata ui, string baseClass) =>
            HttpUtility.HtmlAttributeEncode(ui.Style is null ?
                baseClass :
                $"{baseClass} {ui.Style}");

        private string UiBinding(UiPropertyMetadata ui) =>
            $" data-ui-var=\"{HttpUtility.HtmlAttributeEncode(ui.Key)}\" data-ui-line=\"{_parser.Line}\"";

        private string UiInputBinding(UiPropertyMetadata ui) => UiBinding(ui) + UiModeAttributes(ui);

        private string BuildUiEntry(UiPropertyMetadata ui, string value) =>
            $"<input type=\"text\" class=\"{UiClass(ui, "calcpad-ui-input")}\" value=\"{HttpUtility.HtmlAttributeEncode(value)}\"{UiInputBinding(ui)}>";

        private string BuildUiDropdown(UiPropertyMetadata ui, Func<string, bool> isSelected)
        {
            var selectedIndex = SelectedOption(ui, isSelected);
            var sb = new StringBuilder()
                .Append($"<select class=\"{UiClass(ui, "calcpad-ui-dropdown")}\"{UiBinding(ui)}>");
            for (int i = 0, len = ui.Keys.Length; i < len; ++i)
            {
                var selected = i == selectedIndex ? " selected" : string.Empty;
                sb.Append($"<option value=\"{HttpUtility.HtmlAttributeEncode(ui.Values[i])}\"{selected}>")
                  .Append($"{HttpUtility.HtmlEncode(ui.Keys[i])}</option>");
            }
            return sb.Append("</select>").ToString();
        }

        private string BuildUiRadio(UiPropertyMetadata ui, Func<string, bool> isSelected)
        {
            var selectedIndex = SelectedOption(ui, isSelected);
            var group = HttpUtility.HtmlAttributeEncode($"ui-radio-{ui.Key}");
            var sb = new StringBuilder()
                .Append($"<span class=\"{UiClass(ui, "calcpad-ui-radio")}\"{UiBinding(ui)}>");
            for (int i = 0, len = ui.Keys.Length; i < len; ++i)
            {
                var isChecked = i == selectedIndex ? " checked" : string.Empty;
                sb.Append("<label class=\"calcpad-ui-radio-label\">")
                  .Append($"<input type=\"radio\" name=\"{group}\" value=\"{HttpUtility.HtmlAttributeEncode(ui.Values[i])}\"{isChecked}>")
                  .Append($" {HttpUtility.HtmlEncode(ui.Keys[i])}</label>");
            }
            return sb.Append("</span>").ToString();
        }

        private string BuildUiCheckbox(UiPropertyMetadata ui, string value)
        {
            var isChecked = value.Trim() == "1" ? " checked" : string.Empty;
            return $"<input type=\"checkbox\" class=\"{UiClass(ui, "calcpad-ui-checkbox")}\"{UiBinding(ui)}{isChecked}>";
        }

        private string BuildUiDatagrid(UiPropertyMetadata ui)
        {
            var sb = new StringBuilder()
                .Append($"<div class=\"{UiClass(ui, "calcpad-ui-datagrid")}\"{UiBinding(ui)}")
                .Append($" data-ui-rows=\"{ui.Rows}\" data-ui-columns=\"{ui.Columns}\"")
                .Append($" data-ui-values=\"{HttpUtility.HtmlAttributeEncode(ui.DataValues ?? string.Empty)}\"")
                .Append(UiModeAttributes(ui));
            AppendJsonAttribute(sb, "data-ui-col-headers", ui.ColumnHeaders);
            AppendJsonAttribute(sb, "data-ui-row-headers", ui.RowHeaders);
            AppendJsonAttribute(sb, "data-ui-column-widths", ui.ColumnWidths);
            AppendJsonAttribute(sb, "data-ui-cell-units", FitCellUnits(ui));

            if (ui.Width is { } width)
                sb.Append($" data-ui-width=\"{width}\"");

            if (ui.RowHeaderWidth is { } rowHeaderWidth)
                sb.Append($" data-ui-row-header-width=\"{rowHeaderWidth}\"");

            return sb.Append("></div>").ToString();
        }

        /// <summary>Only written when they differ from the default, so existing output is unchanged.</summary>
        private static string UiModeAttributes(UiPropertyMetadata ui) =>
            ui.IsString ? " data-ui-mode=\"string\"" :
            ui.AllowsExpression ? " data-ui-allow-expression=\"1\"" :
            ui.KeepsUnits ? string.Empty :
            " data-ui-force-units=\"0\"";

        private static void AppendJsonAttribute<T>(StringBuilder sb, string name, T value)
        {
            if (value is not null)
                sb.Append($" {name}=\"{HttpUtility.HtmlAttributeEncode(JsonSerializer.Serialize(value))}\"");
        }

        /// <summary>
        /// The stored units over the grid as drawn. A cell the value never reached takes the
        /// first unit there is, so the literal cannot mix one with a bare number.
        /// </summary>
        private static string[][] FitCellUnits(UiPropertyMetadata ui)
        {
            var units = ui.CellUnits;
            if (units is null)
                return null;

            var fallback = units.SelectMany(row => row).FirstOrDefault(u => !string.IsNullOrEmpty(u));
            if (fallback is null)
                return null;

            var fitted = new string[ui.Rows][];
            for (var r = 0; r < ui.Rows; ++r)
            {
                fitted[r] = new string[ui.Columns];
                for (var c = 0; c < ui.Columns; ++c)
                    fitted[r][c] = r < units.Length && c < units[r].Length ? units[r][c] ?? fallback : fallback;
            }
            return fitted;
        }

        private static void SplitValueAndUnit(string resultHtml, out string value, out string unitHtml)
        {
            var unitStart = resultHtml.IndexOf('<');
            if (unitStart < 0)
            {
                value = resultHtml.Trim();
                unitHtml = string.Empty;
            }
            else if (unitStart == 0)
            {
                value = string.Empty;
                unitHtml = resultHtml;
            }
            else
            {
                value = resultHtml[..unitStart].TrimEnd(ThinSpace, ' ');
                unitHtml = ThinSpace + resultHtml[unitStart..];
            }
            // Angle units follow the number with no markup of their own.
            var i = value.Length;
            while (i > 0 && value[i - 1] is '°' or '′' or '″')
                --i;

            if (i == value.Length)
                return;

            unitHtml = value[i..] + unitHtml;
            value = value[..i];
        }

        private void ResetUiState()
        {
            _lineUiControls = null;
            _pendingUiError = null;
            _uiTakeIndex = 0;
            _uiSkipChars = 0;
            _uiLineOccurrences.Clear();
        }
    }
}
