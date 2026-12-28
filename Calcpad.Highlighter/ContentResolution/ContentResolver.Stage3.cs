using System;
using System.Collections.Generic;
using System.Linq;
using Calcpad.Core;
using Calcpad.Highlighter.Linter.Helpers;
using Calcpad.Highlighter.Linter.Models;
using Calcpad.Highlighter.Parsing;
using Calcpad.Highlighter.Tokenizer;
using Calcpad.Highlighter.Tokenizer.Models;

namespace Calcpad.Highlighter.ContentResolution
{
    /// <summary>
    /// Stage 3: Macro expansion and definition collection.
    /// </summary>
    public partial class ContentResolver
    {
        /// <summary>
        /// STAGE 3: Lines as MacroParser emitted them (definitions removed, macros expanded),
        /// then definition collection.
        /// </summary>
        private Stage3Result ProcessStage3(Stage2Result stage2, Stage1Result stage1, List<OutputLine> outputs)
        {
            var lines = new List<string>(outputs.Count);
            var sourceMap = new Dictionary<int, int>(outputs.Count);
            var macroExpansions = new Dictionary<int, MacroExpansionInfo>();
            List<string> expandedNames = null;
            IReadOnlyList<string> expandedFrom = null;
            foreach (var output in outputs)
            {
                var i = lines.Count;
                lines.Add(output.Text);
                sourceMap[i] = output.Stage2Line;
                if (output.ExpandedMacros is null)
                    continue;

                if (!ReferenceEquals(output.ExpandedMacros, expandedFrom))
                {
                    expandedFrom = output.ExpandedMacros;
                    expandedNames = [.. expandedFrom];
                }
                macroExpansions[i] = new MacroExpansionInfo
                {
                    MacroNames = expandedNames,
                    CallSiteLine = stage2.Lines[output.Stage2Line],
                    CallSiteStage2Line = output.Stage2Line,
                    ContentLineIndex = output.ContentIndex,
                    TotalContentLines = output.ContentCount,
                    SourceColumns = output.Origins is { } origins
                        ? Array.ConvertAll(origins, o => o.Line == output.Stage2Line ? o.Column : -1)
                        : null,
                    Origins = output.Origins
                };
            }

            // Build new includeMap for the filtered lines
            var filteredIncludeMap = new Dictionary<int, SourceInfo>();
            foreach (var kvp in sourceMap)
            {
                if (stage2.IncludeMap.TryGetValue(kvp.Value, out var sourceInfo))
                {
                    filteredIncludeMap[kvp.Key] = sourceInfo;
                }
            }

            // Tokenize in Lint mode: extracts full definition metadata
            var tokenizer = new CalcpadTokenizer();
            tokenizer.SetIncludeMap(filteredIncludeMap);
            tokenizer.SetStringNames(stage2.StringNames);
            tokenizer.SetMacroCalls(stage2.MacroCalls);
            var source = JoinLines(lines);
            var tokenizerResult = tokenizer.Tokenize(source, TokenizerMode.Lint);

            // All definitions come from tokenizer Lint mode
            var variablesWithDefs = tokenizerResult.VariableDefinitions;
            // Some built-ins implicitly define a variable as a side effect (the arg extremum
            // of $Inf/$Sup, the row-permutation vector 'ind' of lu(...)). Emit them as real
            // definitions so they surface in autocomplete and the variables tab too, not just
            // the undefined-variable check.
            CollectImplicitSolverVariables(tokenizerResult, variablesWithDefs);
            CollectLuIndexVariable(tokenizerResult, variablesWithDefs);
            var variables = new HashSet<string>(StringComparer.Ordinal);
            foreach (var v in variablesWithDefs) variables.Add(v.Name);
            // Also include variables from basic tracking (e.g., inside command blocks)
            foreach (var name in tokenizerResult.DefinedVariables.Keys) variables.Add(name);

            var functionsWithParams = tokenizerResult.FunctionDefinitions;
            var functions = new Dictionary<string, FunctionInfo>(StringComparer.Ordinal);
            foreach (var f in functionsWithParams)
            {
                var funcParams = f.Params ?? new List<string>();
                functions[f.Name] = new FunctionInfo
                {
                    LineNumber = f.LineNumber,
                    ParamCount = funcParams.Count,
                    RequiredParamCount = ParsingHelpers.CountRequiredParams(funcParams.Count, f.Defaults),
                    ParamNames = funcParams
                };
            }

            var userDefinedMacros = stage2.UserDefinedMacros
                ?? new Dictionary<string, MacroInfo>(StringComparer.Ordinal);
            var customUnits = tokenizerResult.CustomUnitDefinitions;
            var commandBlockFunctions = tokenizerResult.CommandBlockFunctions;

            // Build TypeTracker from collected definitions
            var typeTracker = new TypeTracker();
            typeTracker.SetTokensByLine(tokenizerResult.TokensByLine);
            var stringDefinitions = new List<VariableDefinition>();
            AddStringDefinitions(stage2, lines, filteredIncludeMap, stringDefinitions, typeTracker);
            PopulateTypeTracker(typeTracker, variablesWithDefs, functionsWithParams, stage2.MacroDefinitions, customUnits);
            typeTracker.ResolveStringTypes();

            // Collect variable assignments and usages from Lint-mode tokens for usage analysis
            var (variableAssignments, variableUsages) = CollectVariableAssignmentsAndUsages(tokenizerResult, lines);

            // Build variable index with source file info and original line mapping
            var variableIndex = BuildVariableIndex(
                variableAssignments, variableUsages, sourceMap, filteredIncludeMap,
                stage2.SourceMap, stage1.SourceMap, stage1.LineContinuationSegments);

            // Build function index from Lint-mode Function tokens
            var functionIndex = BuildFunctionIndex(
                tokenizerResult, functions, sourceMap, filteredIncludeMap,
                stage2.SourceMap, stage1.SourceMap, stage1.LineContinuationSegments);

            // Build macro index from definitions and expansion tracking
            var macroIndex = BuildMacroIndex(
                stage2.MacroDefinitions, macroExpansions, stage2.Lines,
                sourceMap, filteredIncludeMap, stage2.SourceMap, stage1.SourceMap,
                stage2.IncludeMap, stage1.LineContinuationSegments);

            // The definition lists carry Stage3 line numbers (post macro-expansion /
            // include filtering). Consumers that key by original editor lines — the
            // definitions API and the metadata panel — need original lines, so remap
            // them here, after the Stage3-internal indexes (which rely on Stage3 lines)
            // have been built.
            int MapToRootLine(int stage3Line)
            {
                var stage2Line = sourceMap.TryGetValue(stage3Line, out var s2) ? s2 : stage3Line;
                var stage1Line = stage2.SourceMap.TryGetValue(stage2Line, out var s1) ? s1 : stage2Line;
                var (originalLine, _) = MapColumnThroughContinuation(
                    stage1Line, 0, stage1.LineContinuationSegments, stage1.SourceMap);
                return originalLine;
            }

            int MapDefLineToOriginal(int stage3Line) =>
                filteredIncludeMap.TryGetValue(stage3Line, out var info) &&
                info.Source == "include" && info.OriginalLine >= 0
                    ? info.OriginalLine
                    : MapToRootLine(stage3Line);

            variablesWithDefs.AddRange(stringDefinitions);

            var variableFirstLines = new Dictionary<string, int>(StringComparer.Ordinal);
            void AddFirstLine(string name, int stage3Line)
            {
                var line = MapToRootLine(stage3Line);
                if (!variableFirstLines.TryGetValue(name, out var first) || line < first)
                    variableFirstLines[name] = line;
            }
            foreach (var v in variablesWithDefs) AddFirstLine(v.Name, v.LineNumber);
            foreach (var (name, line) in tokenizerResult.DefinedVariables) AddFirstLine(name, line);

            var stringFirstLines = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var (name, line) in stage2.StringNames)
                stringFirstLines[name] = MapToRootLine(line);

            foreach (var f in functionsWithParams) f.LineNumber = MapDefLineToOriginal(f.LineNumber);
            foreach (var v in variablesWithDefs) v.LineNumber = MapDefLineToOriginal(v.LineNumber);
            foreach (var u in customUnits) u.LineNumber = MapDefLineToOriginal(u.LineNumber);

            return new Stage3Result
            {
                Lines = lines,
                SourceMap = sourceMap,
                IncludeMap = filteredIncludeMap,
                MacroExpansions = macroExpansions,
                UserDefinedFunctions = functions,
                FunctionsWithParams = functionsWithParams,
                UserDefinedMacros = userDefinedMacros,
                DefinedVariables = variables,
                VariableFirstLines = variableFirstLines,
                StringFirstLines = stringFirstLines,
                VariablesWithDefinitions = variablesWithDefs,
                CustomUnits = customUnits,
                TypeTracker = typeTracker,
                CommandBlockFunctions = commandBlockFunctions,
                VariableReassignments = tokenizerResult.VariableReassignments,
                OuterScopeAssignments = tokenizerResult.OuterScopeAssignments,
                VariableAssignments = variableAssignments,
                VariableUsages = variableUsages,
                VariableIndex = variableIndex,
                FunctionIndex = functionIndex,
                MacroIndex = macroIndex,
                CallSiteExpansions = BuildCallSiteExpansions(outputs, stage2, stage1)
            };
        }

        /// <summary>
        /// The expanded lines that carry text from each root-document line: its own macro calls,
        /// and for a #def body line, its first expansion.
        /// </summary>
        private static Dictionary<int, List<CallSiteExpansion>> BuildCallSiteExpansions(
            List<OutputLine> outputs, Stage2Result stage2, Stage1Result stage1)
        {
            var result = new Dictionary<int, List<CallSiteExpansion>>();
            var firstCall = new Dictionary<int, int>();
            var byLine = new Dictionary<int, int[]>();
            foreach (var output in outputs)
            {
                if (output.Origins is not { } origins)
                    continue;

                byLine.Clear();
                for (var i = 0; i < origins.Length; i++)
                {
                    var (stage2Line, stage2Column) = origins[i];
                    if (stage2Line < 0 || stage2.IncludeMap.GetValueOrDefault(stage2Line)?.Source != "local")
                        continue;

                    var (line, column) = MapColumnThroughContinuation(
                        stage2.SourceMap.GetValueOrDefault(stage2Line, stage2Line), stage2Column,
                        stage1.LineContinuationSegments, stage1.SourceMap);
                    if (!byLine.TryGetValue(line, out var columns))
                    {
                        if (firstCall.TryAdd(line, output.Stage2Line) || firstCall[line] == output.Stage2Line)
                        {
                            byLine[line] = columns = new int[origins.Length];
                            Array.Fill(columns, -1);
                        }
                        else
                            byLine[line] = columns = null;
                    }
                    if (columns != null)
                        columns[i] = column;
                }

                var callLine = MapColumnThroughContinuation(
                    stage2.SourceMap.GetValueOrDefault(output.Stage2Line, output.Stage2Line), 0,
                    stage1.LineContinuationSegments, stage1.SourceMap).OriginalLine;
                foreach (var (line, columns) in byLine)
                {
                    if (columns == null)
                        continue;

                    if (!result.TryGetValue(line, out var list))
                        result[line] = list = [];

                    list.Add(new CallSiteExpansion(output.Text, columns, callLine));
                }
            }
            return result;
        }

        /// <summary>
        /// Populates the TypeTracker with all definitions in order of appearance.
        /// </summary>
        private static void AddStringDefinitions(Stage2Result stage2, List<string> lines,
            Dictionary<int, SourceInfo> includeMap, List<VariableDefinition> definitions, TypeTracker typeTracker)
        {
            var registered = new HashSet<string>(StringComparer.Ordinal);
            for (var line = 0; line < lines.Count; ++line)
            {
                if (!TryReadStringDeclaration(lines[line], stage2.StringNames, out var name, out var definition, out var known) ||
                    !stage2.StringNames.TryGetValue(name, out var first) || line < first)
                    continue;

                var info = includeMap.GetValueOrDefault(line);
                if (registered.Add(name))
                    AddStringDefinition(name, definition, line, info, definitions);

                typeTracker.RegisterStringVariable(name, definition, line, info?.Source ?? "local", known);
            }
            foreach (var (name, line) in stage2.StringNames.OrderBy(n => n.Value))
            {
                if (!registered.Add(name))
                    continue;

                var info = includeMap.GetValueOrDefault(line);
                AddStringDefinition(name, string.Empty, line, info, definitions);
                typeTracker.RegisterStringVariable(name, string.Empty, line, info?.Source ?? "local");
            }
        }

        // An assignment, a #read with TYPE=X or T, or a #UI line
        private static bool TryReadStringDeclaration(string line, Dictionary<string, int> names, out string name, out string definition, out CalcpadType? type)
        {
            definition = string.Empty;
            type = null;
            if (StringSyntax.TryReadAssignmentTarget(line, out name, out var rhsStart))
            {
                if (!StringSyntax.IsStringExpression(line, rhsStart, names.ContainsKey))
                    return false;

                var end = StringSyntax.ReadStringExpression(line, rhsStart, names.ContainsKey, out _, out _);
                definition = line[rhsStart..end].Trim();
                return true;
            }
            if (StringSyntax.TryReadDataTarget(line, out name))
            {
                var isTable = StringSyntax.ReadTypeOption(line) == 'T';
                definition = isTable ? "#read table" : "#read string";
                type = isTable ? CalcpadType.Table : CalcpadType.String;
                return true;
            }
            if (StringSyntax.TryReadUiTarget(line, out name, out var body) &&
                StringSyntax.TryReadAssignmentTarget(line.AsSpan(body), out _, out var uiRhs))
            {
                var rhs = line.AsSpan(body + uiRhs);
                var end = StringSyntax.ReadStringExpression(rhs, 0, names.ContainsKey, out _, out _);
                definition = rhs[..end].Trim().ToString();
                return true;
            }
            return false;
        }

        private static void AddStringDefinition(string name, string definition, int line, SourceInfo info, List<VariableDefinition> definitions) =>
            definitions.Add(new VariableDefinition
            {
                Name = name,
                Definition = definition,
                LineNumber = line,
                Source = info?.Source ?? "local",
                SourceFile = info?.SourceFile
            });

        private void PopulateTypeTracker(
            TypeTracker typeTracker,
            List<VariableDefinition> variables,
            List<FunctionDefinition> functions,
            List<MacroDefinition> macros,
            List<CustomUnitDefinition> customUnits)
        {
            // Register custom units first (they can be used in expressions)
            foreach (var unit in customUnits)
            {
                var unitInfo = typeTracker.RegisterCustomUnit(unit.Name, unit.Definition, unit.LineNumber, 0, unit.Source);
                unitInfo.Description = unit.Description;
            }

            // Register functions
            foreach (var func in functions)
            {
                VariableInfo info;
                if (func.CommandBlock != null)
                {
                    // Command block function - use RegisterCommandBlockFunction for proper return type inference
                    info = typeTracker.RegisterCommandBlockFunction(
                        func.Name,
                        func.Params,
                        func.CommandBlock.Statements,
                        func.LineNumber,
                        0,
                        func.Source,
                        func.IsConst);
                }
                else
                {
                    // Normal function - use the expression for return type inference
                    info = typeTracker.RegisterFunction(func.Name, func.Params, func.Expression ?? "", func.LineNumber, 0, func.Source, func.IsConst);
                }
                // Copy metadata from definition comment
                info.Description = func.Description;
                info.ParamTypes = func.ParamTypes;
                info.ParamDescriptions = func.ParamDescriptions;

                // A declared return type in the metadata comment overrides inference.
                var declaredReturn = DefinitionMetadata.ParseFunctionReturnType(func.ReturnType);
                if (declaredReturn.HasValue)
                    info.ReturnType = declaredReturn.Value;
            }

            // Register macros
            foreach (var macro in macros)
            {
                var isInline = macro.Content.Count == 1 && !string.IsNullOrWhiteSpace(macro.Content[0]);
                VariableInfo info;
                if (isInline)
                {
                    info = typeTracker.RegisterInlineMacro(macro.Name, macro.Params ?? new List<string>(), macro.Content[0], macro.LineNumber, 0, macro.Source);
                }
                else
                {
                    info = typeTracker.RegisterMultilineMacro(macro.Name, macro.Params ?? new List<string>(), macro.LineNumber, 0, macro.Source);
                }
                // Copy metadata from definition comment
                info.Description = macro.Description;
                info.ParamTypes = macro.ParamTypes;
                info.ParamDescriptions = macro.ParamDescriptions;
            }

            // Register variables (in order - this handles type changes correctly)
            foreach (var variable in variables)
            {
                VariableInfo info;
                // #read variables have known types: matrix (default) or vector (TYPE=V)
                if (variable.Definition == "#read matrix")
                {
                    info = typeTracker.RegisterReadVariable(variable.Name, isVector: false, variable.LineNumber, 0, variable.Source);
                }
                else if (variable.Definition == "#read vector")
                {
                    info = typeTracker.RegisterReadVariable(variable.Name, isVector: true, variable.LineNumber, 0, variable.Source);
                }
                else
                {
                    info = typeTracker.RegisterVariable(variable.Name, variable.Definition, variable.LineNumber, 0, variable.Source, variable.IsConst);
                }
                // Copy metadata from definition comment
                info.Description = variable.Description;
            }
        }


        /// <summary>
        /// Scans Lint-mode tokens to collect all variable assignment and usage positions.
        /// Assignments are Variable tokens on the left side of = (not comparison operators);
        /// usages are all other Variable tokens.
        /// </summary>
        private static (List<(string Name, int Line, int Column, int Length)> Assignments,
                         List<(string Name, int Line, int Column)> Usages)
            CollectVariableAssignmentsAndUsages(TokenizerResult tokenizerResult, List<string> lines)
        {
            var assignments = new List<(string, int, int, int)>();
            var usages = new List<(string, int, int)>();
            var assignmentPositions = new HashSet<(int Line, int Column)>();

            // First pass: identify assignment targets per line
            foreach (var lineEntry in tokenizerResult.TokensByLine)
            {
                var lineNumber = lineEntry.Key;
                var tokens = lineEntry.Value;

                // Skip empty/comment lines (same filtering as the linter). Directives are
                // scanned from their expression onwards, so '#UI L = 10m' still registers
                // an assignment while the keyword itself is ignored.
                if (lineNumber < 0 || lineNumber >= lines.Count)
                    continue;
                var line = lines[lineNumber];
                if (LineParser.ShouldSkipLine(line))
                    continue;

                var expressionStart = 0;
                if (LineParser.IsDirectiveLine(line.Trim()))
                {
                    expressionStart = LineParser.GetDirectiveExpressionStart(line);
                    if (expressionStart < 0)
                        continue;
                }

                // Find first Variable token on the line
                Token? firstVar = null;

                for (int t = 0; t < tokens.Count; t++)
                {
                    var token = tokens[t];
                    if (token.Column < expressionStart)
                        continue;

                    if (firstVar == null && token.Type == TokenType.Variable)
                        firstVar = token;

                    if (token.Type != TokenType.Operator || token.Text != "=")
                        continue;

                    // Check it's not a comparison operator (==, <=, >=, !=)
                    bool isComparison = false;
                    if (t > 0)
                    {
                        var prev = tokens[t - 1];
                        if (prev.Type == TokenType.Operator &&
                            prev.Column + prev.Length == token.Column &&
                            (prev.Text == "<" || prev.Text == ">" || prev.Text == "!" || prev.Text == "="))
                            isComparison = true;
                    }
                    if (t + 1 < tokens.Count)
                    {
                        var next = tokens[t + 1];
                        if (next.Type == TokenType.Operator &&
                            token.Column + token.Length == next.Column &&
                            next.Text == "=")
                            isComparison = true;
                    }

                    if (!isComparison && firstVar.HasValue)
                    {
                        var v = firstVar.Value;
                        assignments.Add((v.Text, v.Line, v.Column, v.Length));
                        assignmentPositions.Add((v.Line, v.Column));
                    }
                    break;
                }
            }

            // Second pass: collect all Variable tokens that are NOT assignment targets
            foreach (var token in tokenizerResult.Tokens)
            {
                if (token.Type != TokenType.Variable)
                    continue;

                if (assignmentPositions.Contains((token.Line, token.Column)))
                    continue;

                usages.Add((token.Text, token.Line, token.Column));
            }

            for (var i = 0; i < lines.Count; i++)
                AddStringArgumentUsages(lines[i], i, usages);

            return (assignments, usages);
        }

        // HTML and Markdown lines give no tokens, but a string function there reads variables
        private static void AddStringArgumentUsages(string line, int row, List<(string, int, int)> usages)
        {
            for (var open = line.IndexOf("$(", StringComparison.Ordinal); open >= 0;
                open = line.IndexOf("$(", open + 1, StringComparison.Ordinal))
            {
                var start = StringSyntax.NameStart(line, open);
                var close = start < 0 || !StringCalculator.IsFunction(line[start..(open + 1)]) ? -1 : StringSyntax.FindClose(line, open + 1);
                for (var i = open + 2; i < close;)
                {
                    if (line[i] is '\'' or '"' && StringSyntax.LiteralEnd(line, i) is var end && end > i)
                    {
                        i = end;
                        continue;
                    }
                    if (!StringSyntax.IsNameChar(line[i]))
                    {
                        ++i;
                        continue;
                    }
                    var from = i;
                    while (i < close && StringSyntax.IsNameChar(line[i]))
                        ++i;

                    var isKeyword = line.AsSpan(i, close - i).TrimStart().StartsWith("=") &&
                        StringCalculator.IndexOfParameter(line[start..(open + 1)], line.AsSpan(from, i - from)) >= 0;
                    if (!isKeyword)
                        usages.Add((line[from..i], row, from));
                }
            }
        }

        /// <summary>
        /// Registers the variables that $Inf and $Sup implicitly define: for a solver whose
        /// counter is <c>k</c>, the argument extremum is exposed as <c>k_inf</c> / <c>k_sup</c>
        /// (see MathParser.SolveBlock), and being global they must resolve as defined and appear
        /// in autocomplete. A brace stack tracks the enclosing command per '@', so nested solvers
        /// attribute each counter to the correct command.
        /// </summary>
        private static void CollectImplicitSolverVariables(
            TokenizerResult tokenizerResult, List<VariableDefinition> variablesWithDefs)
        {
            var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var v in variablesWithDefs) existing.Add(v.Name);

            var scopeSuffixes = new Stack<string>();
            string pendingSuffix = null;
            var afterAt = false;
            foreach (var token in tokenizerResult.Tokens)
            {
                if (token.Type == TokenType.Command)
                {
                    pendingSuffix = token.Text.Equals("$Inf", StringComparison.OrdinalIgnoreCase) ? "_inf"
                                  : token.Text.Equals("$Sup", StringComparison.OrdinalIgnoreCase) ? "_sup"
                                  : null;
                }
                else if (token.Type == TokenType.Bracket && token.Text == "{")
                {
                    scopeSuffixes.Push(pendingSuffix);
                    pendingSuffix = null;
                    afterAt = false;
                }
                else if (token.Type == TokenType.Bracket && token.Text == "}")
                {
                    if (scopeSuffixes.Count > 0) scopeSuffixes.Pop();
                    afterAt = false;
                }
                else if (token.Type == TokenType.Operator && token.Text == "@")
                {
                    afterAt = scopeSuffixes.Count > 0 && scopeSuffixes.Peek() != null;
                }
                else if (afterAt && (token.Type == TokenType.Variable || token.Type == TokenType.LocalVariable))
                {
                    var name = token.Text + scopeSuffixes.Peek();
                    afterAt = false;
                    if (existing.Add(name))
                        variablesWithDefs.Add(new VariableDefinition
                        {
                            Name = name,
                            Definition = scopeSuffixes.Peek() == "_sup" ? "$Sup argument (maximizer)" : "$Inf argument (minimizer)",
                            LineNumber = token.Line,
                            Source = "local"
                        });
                }
            }
        }

        /// <summary>
        /// lu(...) writes the row-permutation vector into a global variable named <c>ind</c>
        /// (see MathParser.Compiler/Evaluator). Register it as defined at the first lu call so
        /// later references resolve and it appears in autocomplete / the variables tab.
        /// </summary>
        private static void CollectLuIndexVariable(
            TokenizerResult tokenizerResult, List<VariableDefinition> variablesWithDefs)
        {
            foreach (var v in variablesWithDefs)
                if (v.Name.Equals("ind", StringComparison.OrdinalIgnoreCase))
                    return;

            foreach (var token in tokenizerResult.Tokens)
            {
                if (token.Type == TokenType.Function && token.Text.Equals("lu", StringComparison.OrdinalIgnoreCase))
                {
                    variablesWithDefs.Add(new VariableDefinition
                    {
                        Name = "ind",
                        Definition = "lu(...) row-permutation index vector",
                        LineNumber = token.Line,
                        Source = "local"
                    });
                    return;
                }
            }
        }

        /// <summary>
        /// Builds a variable index mapping each variable name to all its occurrences (assignments and usages),
        /// with positions mapped back to original source lines and annotated with include file info.
        /// </summary>
        private static Dictionary<string, List<SymbolLocation>> BuildVariableIndex(
            List<(string Name, int Line, int Column, int Length)> assignments,
            List<(string Name, int Line, int Column)> usages,
            Dictionary<int, int> stage3ToStage2Map,
            Dictionary<int, SourceInfo> includeMap,
            Dictionary<int, int> stage2ToStage1Map,
            Dictionary<int, int> stage1ToOriginalMap,
            Dictionary<int, List<LineContinuationSegment>> lineContinuationSegments)
        {
            var index = new Dictionary<string, List<SymbolLocation>>(StringComparer.Ordinal);

            // Map a stage3 position to original line + adjusted column, using continuation segments
            (int OriginalLine, int AdjustedColumn) MapPositionToOriginal(int stage3Line, int column)
            {
                var stage2Line = stage3ToStage2Map.TryGetValue(stage3Line, out var s2) ? s2 : stage3Line;
                var stage1Line = stage2ToStage1Map.TryGetValue(stage2Line, out var s1) ? s1 : stage2Line;
                return MapColumnThroughContinuation(stage1Line, column, lineContinuationSegments, stage1ToOriginalMap);
            }

            (string Source, string SourceFile, int OriginalLine) GetSourceInfo(int stage3Line)
            {
                if (includeMap.TryGetValue(stage3Line, out var info))
                    return (info.Source, info.SourceFile, info.OriginalLine);
                return ("local", null, -1);
            }

            // Add assignments
            foreach (var (name, line, column, length) in assignments)
            {
                var (source, sourceFile, includeOriginalLine) = GetSourceInfo(line);
                int originalLine, adjustedColumn;
                if (source == "include" && includeOriginalLine >= 0)
                {
                    originalLine = includeOriginalLine;
                    adjustedColumn = column;
                }
                else
                {
                    (originalLine, adjustedColumn) = MapPositionToOriginal(line, column);
                }

                if (!index.TryGetValue(name, out var locations))
                {
                    locations = new List<SymbolLocation>();
                    index[name] = locations;
                }

                locations.Add(new SymbolLocation
                {
                    Line = originalLine,
                    Column = adjustedColumn,
                    Length = length,
                    Source = source,
                    SourceFile = sourceFile,
                    IsAssignment = true
                });
            }

            // Add usages
            foreach (var (name, line, column) in usages)
            {
                var (source, sourceFile, includeOriginalLine) = GetSourceInfo(line);
                int originalLine, adjustedColumn;
                if (source == "include" && includeOriginalLine >= 0)
                {
                    originalLine = includeOriginalLine;
                    adjustedColumn = column;
                }
                else
                {
                    (originalLine, adjustedColumn) = MapPositionToOriginal(line, column);
                }

                if (!index.TryGetValue(name, out var locations))
                {
                    locations = new List<SymbolLocation>();
                    index[name] = locations;
                }

                locations.Add(new SymbolLocation
                {
                    Line = originalLine,
                    Column = adjustedColumn,
                    Length = name.Length,
                    Source = source,
                    SourceFile = sourceFile,
                    IsAssignment = false
                });
            }

            return index;
        }

        /// <summary>
        /// Builds a function index mapping each user-defined function name to all its occurrences
        /// (definition and call sites), with positions mapped back to original source lines.
        /// </summary>
        private static Dictionary<string, List<SymbolLocation>> BuildFunctionIndex(
            TokenizerResult tokenizerResult,
            Dictionary<string, FunctionInfo> userDefinedFunctions,
            Dictionary<int, int> stage3ToStage2Map,
            Dictionary<int, SourceInfo> includeMap,
            Dictionary<int, int> stage2ToStage1Map,
            Dictionary<int, int> stage1ToOriginalMap,
            Dictionary<int, List<LineContinuationSegment>> lineContinuationSegments)
        {
            var index = new Dictionary<string, List<SymbolLocation>>(StringComparer.Ordinal);

            if (userDefinedFunctions.Count == 0)
                return index;

            // Map a stage3 position to original line + adjusted column, using continuation segments
            (int OriginalLine, int AdjustedColumn) MapPositionToOriginal(int stage3Line, int column)
            {
                var stage2Line = stage3ToStage2Map.TryGetValue(stage3Line, out var s2) ? s2 : stage3Line;
                var stage1Line = stage2ToStage1Map.TryGetValue(stage2Line, out var s1) ? s1 : stage2Line;
                return MapColumnThroughContinuation(stage1Line, column, lineContinuationSegments, stage1ToOriginalMap);
            }

            (string Source, string SourceFile, int OriginalLine) GetSourceInfo(int stage3Line)
            {
                if (includeMap.TryGetValue(stage3Line, out var info))
                    return (info.Source, info.SourceFile, info.OriginalLine);
                return ("local", null, -1);
            }

            // Track definition lines per function so we can mark the defining token as
            // IsAssignment=true. The definition token isn't necessarily at column 0 — a
            // leading comment (e.g. 'text'a(x) = x) shifts it right — so match on the
            // name and line and take the first occurrence (recursive self-calls stay usages).
            var definitionLines = new HashSet<(string Name, int Line)>();
            foreach (var funcDef in tokenizerResult.FunctionDefinitions)
            {
                if (userDefinedFunctions.ContainsKey(funcDef.Name))
                {
                    definitionLines.Add((funcDef.Name, funcDef.LineNumber));
                }
            }
            var markedDefinitions = new HashSet<(string Name, int Line)>();

            // Scan all Function tokens, only index user-defined functions
            foreach (var token in tokenizerResult.Tokens)
            {
                if (token.Type != TokenType.Function)
                    continue;

                if (!userDefinedFunctions.ContainsKey(token.Text))
                    continue;

                var (source, sourceFile, includeOriginalLine) = GetSourceInfo(token.Line);
                int originalLine, adjustedColumn;
                if (source == "include" && includeOriginalLine >= 0)
                {
                    originalLine = includeOriginalLine;
                    adjustedColumn = token.Column;
                }
                else
                {
                    (originalLine, adjustedColumn) = MapPositionToOriginal(token.Line, token.Column);
                }
                var isDefinition = definitionLines.Contains((token.Text, token.Line))
                    && markedDefinitions.Add((token.Text, token.Line));

                if (!index.TryGetValue(token.Text, out var locations))
                {
                    locations = new List<SymbolLocation>();
                    index[token.Text] = locations;
                }

                locations.Add(new SymbolLocation
                {
                    Line = originalLine,
                    Column = adjustedColumn,
                    Length = token.Length,
                    Source = source,
                    SourceFile = sourceFile,
                    IsAssignment = isDefinition
                });
            }

            return index;
        }

        /// <summary>
        /// Builds a macro index mapping each macro name to all its occurrences (definitions and call sites).
        /// Definitions come from Stage 2 macro collection; call sites from macro expansion tracking.
        /// </summary>
        private static Dictionary<string, List<SymbolLocation>> BuildMacroIndex(
            List<MacroDefinition> macroDefinitions,
            Dictionary<int, MacroExpansionInfo> macroExpansions,
            List<string> stage2Lines,
            Dictionary<int, int> stage3ToStage2Map,
            Dictionary<int, SourceInfo> stage3IncludeMap,
            Dictionary<int, int> stage2ToStage1Map,
            Dictionary<int, int> stage1ToOriginalMap,
            Dictionary<int, SourceInfo> stage2IncludeMap,
            Dictionary<int, List<LineContinuationSegment>> lineContinuationSegments)
        {
            var index = new Dictionary<string, List<SymbolLocation>>(StringComparer.Ordinal);

            if (macroDefinitions.Count == 0)
                return index;

            // Map a stage2 line + column to original line + adjusted column, using continuation segments
            (int OriginalLine, int AdjustedColumn) MapStage2PositionToOriginal(int stage2Line, int column)
            {
                var stage1Line = stage2ToStage1Map.TryGetValue(stage2Line, out var s1) ? s1 : stage2Line;
                return MapColumnThroughContinuation(stage1Line, column, lineContinuationSegments, stage1ToOriginalMap);
            }

            (string Source, string SourceFile, int OriginalLine) GetStage2SourceInfo(int stage2Line)
            {
                if (stage2IncludeMap.TryGetValue(stage2Line, out var info))
                    return (info.Source, info.SourceFile, info.OriginalLine);
                return ("local", null, -1);
            }

            // Add definitions
            foreach (var macroDef in macroDefinitions)
            {
                var (source, sourceFile, includeOriginalLine) = GetStage2SourceInfo(macroDef.LineNumber);

                // Find column of macro name in the merged stage2 line
                var mergedColumn = 0;
                if (macroDef.LineNumber >= 0 && macroDef.LineNumber < stage2Lines.Count)
                {
                    var nameIdx = FindMacroNameColumn(stage2Lines[macroDef.LineNumber], macroDef.Name);
                    if (nameIdx >= 0) mergedColumn = nameIdx;
                }

                int originalLine, adjustedColumn;
                if (source == "include" && includeOriginalLine >= 0)
                {
                    originalLine = includeOriginalLine;
                    adjustedColumn = mergedColumn;
                }
                else
                {
                    (originalLine, adjustedColumn) = MapStage2PositionToOriginal(macroDef.LineNumber, mergedColumn);
                }

                if (!index.TryGetValue(macroDef.Name, out var locations))
                {
                    locations = new List<SymbolLocation>();
                    index[macroDef.Name] = locations;
                }

                locations.Add(new SymbolLocation
                {
                    Line = originalLine,
                    Column = adjustedColumn,
                    Length = macroDef.Name.Length,
                    Source = source ?? "local",
                    SourceFile = sourceFile,
                    IsAssignment = true
                });
            }

            // Add call sites from macro expansion tracking
            // Each unique (macroName, callSiteStage2Line) pair represents one call site
            var seenCallSites = new HashSet<(string Name, int Stage2Line)>();

            foreach (var kvp in macroExpansions)
            {
                var expansion = kvp.Value;
                var stage2Line = expansion.CallSiteStage2Line;

                foreach (var macroName in expansion.MacroNames)
                {
                    if (!seenCallSites.Add((macroName, stage2Line)))
                        continue; // Already tracked this call site

                    // Locate the macro name on the call line, requiring a proper name
                    // boundary. expansion.MacroNames includes macros pulled in by nested/
                    // recursive expansion (e.g. doubleCheck$'s body calls double$), which
                    // are not literally on this line — skip those rather than recording a
                    // bogus column-0 location that would shadow the real call.
                    if (stage2Line < 0 || stage2Line >= stage2Lines.Count)
                        continue;
                    var mergedColumn = FindMacroNameColumn(stage2Lines[stage2Line], macroName);
                    if (mergedColumn < 0)
                        continue;

                    var (source, sourceFile, includeOriginalLine) = GetStage2SourceInfo(stage2Line);

                    int originalLine, adjustedColumn;
                    if (source == "include" && includeOriginalLine >= 0)
                    {
                        originalLine = includeOriginalLine;
                        adjustedColumn = mergedColumn;
                    }
                    else
                    {
                        (originalLine, adjustedColumn) = MapStage2PositionToOriginal(stage2Line, mergedColumn);
                    }

                    if (!index.TryGetValue(macroName, out var locations))
                    {
                        locations = new List<SymbolLocation>();
                        index[macroName] = locations;
                    }

                    locations.Add(new SymbolLocation
                    {
                        Line = originalLine,
                        Column = adjustedColumn,
                        Length = macroName.Length,
                        Source = source ?? "local",
                        SourceFile = sourceFile,
                        IsAssignment = false
                    });
                }
            }

            // Add macro calls found inside macro definition bodies: multiline bodies (between
            // #def and #end def) are skipped in Stage 3, so the expansion-based tracking above
            // never sees their references. Inline macro content (after '=') is also scanned.
            var allMacroNameSet = new HashSet<string>(StringComparer.Ordinal);
            foreach (var md in macroDefinitions)
                allMacroNameSet.Add(md.Name);

            foreach (var macroDef in macroDefinitions)
            {
                if (macroDef.Content == null || macroDef.Content.Count == 0)
                    continue;

                // Parameter names should not be treated as macro calls
                var paramNames = new HashSet<string>(StringComparer.Ordinal);
                if (macroDef.Params != null)
                    foreach (var p in macroDef.Params)
                        paramNames.Add(p);

                // Determine if inline macro (#def name$ = content) vs multiline (#def name$ ... #end def)
                bool isInlineMacro = false;
                int inlineContentStartCol = -1;
                if (macroDef.LineNumber >= 0 && macroDef.LineNumber < stage2Lines.Count)
                {
                    var defLine = stage2Lines[macroDef.LineNumber];
                    var trimmedDefSpan = defLine.AsSpan().TrimStart();
                    if (trimmedDefSpan.StartsWith("#def ", StringComparison.OrdinalIgnoreCase))
                        isInlineMacro = HasEqualsOutsideParens(trimmedDefSpan, 5);

                    if (isInlineMacro)
                    {
                        // Find '=' position in the actual (untrimmed) line to mark content start
                        int leadingSpaces = defLine.Length - trimmedDefSpan.Length;
                        int depth = 0;
                        for (int ci = leadingSpaces + 5; ci < defLine.Length; ci++)
                        {
                            if (defLine[ci] == '(') depth++;
                            else if (defLine[ci] == ')') depth--;
                            else if (defLine[ci] == '=' && depth == 0)
                            {
                                inlineContentStartCol = ci + 1;
                                break;
                            }
                        }
                    }
                }

                // Determine which stage2 lines to scan
                int bodyStartLine, bodyEndLine;
                if (isInlineMacro)
                {
                    bodyStartLine = macroDef.LineNumber;
                    bodyEndLine = macroDef.LineNumber;
                }
                else
                {
                    bodyStartLine = macroDef.LineNumber + 1;
                    bodyEndLine = macroDef.LineNumber + macroDef.Content.Count;
                }

                for (int s2Line = bodyStartLine; s2Line <= bodyEndLine && s2Line >= 0 && s2Line < stage2Lines.Count; s2Line++)
                {
                    var lineText = stage2Lines[s2Line];
                    if (string.IsNullOrEmpty(lineText) || !lineText.AsSpan().Contains('$'))
                        continue;

                    // For inline macros, only scan after the '=' to skip the definition name
                    int scanStart = (isInlineMacro && s2Line == macroDef.LineNumber && inlineContentStartCol >= 0)
                        ? inlineContentStartCol : 0;

                    for (int ci = scanStart; ci < lineText.Length; ci++)
                    {
                        if (lineText[ci] != '$') continue;

                        // Work backwards from $ to find the start of the macro name
                        int nameStart = ci;
                        while (nameStart > 0 && CalcpadCharacterHelpers.IsMacroLetter(lineText[nameStart - 1], ci - nameStart))
                            nameStart--;

                        if (nameStart >= ci) continue; // No name characters before $

                        var candidateName = lineText.Substring(nameStart, ci - nameStart + 1);

                        // Skip parameters and unknown names
                        if (paramNames.Contains(candidateName)) continue;
                        if (!allMacroNameSet.Contains(candidateName)) continue;

                        var (source, sourceFile, includeOriginalLine) = GetStage2SourceInfo(s2Line);
                        int originalLine, adjustedColumn;
                        if (source == "include" && includeOriginalLine >= 0)
                        {
                            originalLine = includeOriginalLine;
                            adjustedColumn = nameStart;
                        }
                        else
                        {
                            (originalLine, adjustedColumn) = MapStage2PositionToOriginal(s2Line, nameStart);
                        }

                        if (!index.TryGetValue(candidateName, out var locations))
                        {
                            locations = new List<SymbolLocation>();
                            index[candidateName] = locations;
                        }

                        locations.Add(new SymbolLocation
                        {
                            Line = originalLine,
                            Column = adjustedColumn,
                            Length = candidateName.Length,
                            Source = source ?? "local",
                            SourceFile = sourceFile,
                            IsAssignment = false
                        });
                    }
                }
            }

            return index;
        }

        /// <summary>
        /// Finds the column of a macro-name occurrence in a line, requiring that the character
        /// before it is not a macro-name letter, so a shorter macro name cannot match inside a
        /// longer one ("check$" must not match inside "doubleCheck$"). Returns -1 when the name
        /// does not appear as a standalone macro reference.
        /// </summary>
        private static int FindMacroNameColumn(string line, string macroName)
        {
            int from = 0;
            while (from <= line.Length - macroName.Length)
            {
                int idx = line.IndexOf(macroName, from, StringComparison.Ordinal);
                if (idx < 0) return -1;
                if (idx == 0 || !CalcpadCharacterHelpers.IsMacroLetter(line[idx - 1], 1))
                    return idx;
                from = idx + 1;
            }
            return -1;
        }

        /// <summary>
        /// Maps a column position in a merged stage1 line back to the correct original line and adjusted column,
        /// using LineContinuationSegments. If the stage1 line has no continuation segments, falls back to the
        /// simple stage1→original map with the raw column.
        /// </summary>
        private static (int OriginalLine, int AdjustedColumn) MapColumnThroughContinuation(
            int stage1Line, int column,
            Dictionary<int, List<LineContinuationSegment>> lineContinuationSegments,
            Dictionary<int, int> stage1ToOriginalMap)
        {
            if (lineContinuationSegments != null &&
                lineContinuationSegments.TryGetValue(stage1Line, out var segments))
            {
                foreach (var seg in segments)
                {
                    if (column >= seg.StartColumn && column < seg.StartColumn + seg.Length)
                        return (seg.OriginalLine, column - seg.StartColumn);
                }
                // Column past all segments — use last segment
                if (segments.Count > 0)
                {
                    var lastSeg = segments[segments.Count - 1];
                    if (column >= lastSeg.StartColumn)
                        return (lastSeg.OriginalLine, column - lastSeg.StartColumn);
                }
            }

            var originalLine = stage1ToOriginalMap.TryGetValue(stage1Line, out var orig) ? orig : stage1Line;
            return (originalLine, column);
        }

        /// <summary>
        /// Checks if a #def line has an '=' at parenthesis depth 0, indicating an inline macro definition.
        /// Scans from startPos (after "#def ") to avoid false positives from '=' inside parentheses.
        /// </summary>
        private static bool HasEqualsOutsideParens(ReadOnlySpan<char> line, int startPos)
        {
            int depth = 0;
            for (int i = startPos; i < line.Length; i++)
            {
                var c = line[i];
                if (c == '(') depth++;
                else if (c == ')') depth--;
                else if (c == '=' && depth == 0) return true;
            }
            return false;
        }
    }
}
