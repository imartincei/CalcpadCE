using System;
using System.Collections.Generic;
using Calcpad.Highlighter.ContentResolution;
using Calcpad.Highlighter.Linter.Constants;
using Calcpad.Highlighter.Linter.Helpers;
using Calcpad.Highlighter.Tokenizer.Models;

namespace Calcpad.Highlighter.Tokenizer
{
    public partial class CalcpadTokenizer
    {
        // ── Definition tracking state ──────────────────────────────

        private readonly HashSet<string> _definedVariables = new(StringComparer.Ordinal);
        private readonly HashSet<string> _definedFunctions = new(StringComparer.Ordinal);
        private readonly HashSet<string> _definedMacros = new(StringComparer.Ordinal);
        private readonly HashSet<string> _definedUnits = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _localVariables = new(StringComparer.Ordinal);
        // Only these accept keyword arguments
        private readonly HashSet<string> _functionsWithDefaults = new(StringComparer.Ordinal);

        // Variables the expanded content defines (includes, macros), by first source line.
        private IReadOnlyDictionary<string, int> _resolvedVariableLines;

        // The tokenizer whose definitions this one also sees
        private CalcpadTokenizer _parent;

        // Tracks #read keyword in all modes (not just Lint) so the next variable can be
        // recorded as a definition.
        private bool _expectingReadVariable;

        // True before the first non-comment code token on a line, suppressing the Variable→Units
        // fallback at definition sites (e.g. "a = 42" where "a" is also the built-in unit Are).
        // Without it the definition never enters _definedVariables, cascading all later uses to
        // Units.
        private bool _beforeFirstCodeToken;

        // For tracking potential definitions during tokenization
        private string _pendingVariableName = null;
        private int _pendingVariableLine = -1;
        private string _pendingFunctionName = null;
        private bool _pendingHasDefault;
        private int _pendingFunctionLine = -1;
        private int _pendingFunctionParenDepth = 0;  // Track paren depth within function definition

        /// <summary>
        /// Resets all definition tracking state for a new tokenization pass.
        /// </summary>
        private void ResetTypeResolutionState()
        {
            _definedVariables.Clear();
            _definedFunctions.Clear();
            _definedMacros.Clear();
            _definedUnits.Clear();
            _functionsWithDefaults.Clear();
            _expectingReadVariable = false;
        }

        // ── Type resolution ────────────────────────────────────────

        /// <summary>
        /// Resolve token type based on context. Does not detect errors - that's the linter's job.
        /// </summary>
        private TokenType ResolveType(TokenType type, string text)
        {
            switch (type)
            {
                case TokenType.Function:
                    // Keep as function if it's known or being defined here (f(x) = ...)
                    // Unknown function calls become Variable so the linter can flag them
                    if (!IsKnownFunction(text) && !_state.IsFunctionDefinition)
                        return TokenType.Variable;
                    break;

                case TokenType.Variable:
                    // Check for "to" or "from" keywords in data exchange context
                    if (_state.IsDataExchangeKeyword)
                    {
                        if (text.Equals("to", StringComparison.OrdinalIgnoreCase) ||
                            text.Equals("from", StringComparison.OrdinalIgnoreCase))
                        {
                            _state.ExpectingFilePath = true;
                            return TokenType.DataExchangeKeyword;
                        }
                        // Check for option keywords
                        if (text.Equals("sep", StringComparison.OrdinalIgnoreCase) ||
                            text.Equals("type", StringComparison.OrdinalIgnoreCase))
                        {
                            return TokenType.DataExchangeKeyword;
                        }
                    }
                    // Check if this is a macro parameter (inside #def macro$(...) parentheses)
                    if (_state.IsInFunctionParams && _state.HasMacro)
                    {
                        _macroParameters.Add(text);
                        return TokenType.MacroParameter;
                    }
                    // Check if this is a known macro parameter (in macro body)
                    if (_inMacroDefinition && _macroParameters.Contains(text))
                    {
                        return TokenType.MacroParameter;
                    }
                    // A keyword argument names a parameter of the called function.
                    if (IsKeywordArgumentName(text))
                        return TokenType.LocalVariable;
                    // Check if this is a local variable (function param, command scope var, etc.)
                    if (_state.IsInFunctionParams || _state.IsAfterAtOrAmp)
                    {
                        _localVariables.Add(text);
                        _state.IsAfterAtOrAmp = false; // Reset after capturing the variable
                        return TokenType.LocalVariable;
                    }
                    // Check if it's a known local variable (defined earlier in this line)
                    if (_localVariables.Contains(text))
                        return TokenType.LocalVariable;
                    // Check if it's a known defined variable
                    if (IsKnownVariable(text))
                        return TokenType.Variable;
                    // If not a known variable, fall back to unit when it is a valid unit name,
                    // which is what makes "ft" in "x = 5*ft" a unit. The exception is the first
                    // identifier position on a line, which is a variable definition ("a = 42",
                    // "#const h = 6", "#UI L = 10m"): falling back to Units there would keep it
                    // out of _definedVariables and cascade every later use to Units as well.
                    if (IsKnownUnit(text) &&
                        !_beforeFirstCodeToken &&
                        !_state.IsDataExchangeKeyword)
                        return TokenType.Units;
                    // Otherwise keep as variable - linter will detect if undefined
                    break;

                case TokenType.Keyword:
                    var trimmed = text.TrimEnd();
                    if (CalcpadBuiltIns.Keywords.Contains(trimmed))
                    {
                        _state.Keyword = trimmed;
                        // Check for data exchange keywords (#read, #write, #append)
                        // Don't set ExpectingFilePath here - file path comes after "from" or "to"
                        _state.IsDataExchangeKeyword = IsDataExchangeKeyword(trimmed);
                        // Note: #for loop variables are global in Calcpad, not local
                        // They persist after the loop ends, so don't mark as LocalVariable
                    }
                    else if (CalcpadBuiltIns.ControlBlockKeywords.Contains(trimmed) ||
                             CalcpadBuiltIns.EndKeywords.Contains(trimmed))
                    {
                        // Set Keyword for control block keywords (#for, #while, etc.) and
                        // end keywords (#end if, #loop, etc.) so that ':' in range expressions
                        // like "#for i = 1 : 5" is treated as Operator, not as a format delimiter.
                        _state.Keyword = trimmed;
                    }
                    // Check for #end def to exit macro definition
                    if (trimmed.Equals("#end def", StringComparison.OrdinalIgnoreCase))
                    {
                        _inMacroDefinition = false;
                        _macroParameters.Clear();
                    }
                    // Keep as keyword even if invalid - linter will detect
                    break;

                case TokenType.Command:
                    // Track that we're entering a command (will become command block when { is seen)
                    break;

                case TokenType.Macro:
                    // Keep as macro - linter will detect if undefined
                    break;

                case TokenType.Units:
                    if (_state.IsUnitsAfterNumber)
                        break;
                    // If this is classified as Units but is actually a known local variable,
                    // reclassify it. This handles cases like "f(g) = 4*g" where g after the
                    // operator might be initially classified as Units due to PreviousType tracking.
                    if (_localVariables.Contains(text))
                        return TokenType.LocalVariable;
                    // If it's a known defined variable, treat as variable
                    if (IsKnownVariable(text))
                        return TokenType.Variable;
                    // Keep as units - linter will validate if it's a valid unit
                    break;
            }

            return type;
        }

        private TokenType InitType(char c, TokenType current)
        {
            if (c == '$')
                return TokenType.Command;

            if (c == '#')
                return _state.IsLeading ? TokenType.Keyword : TokenType.Bracket;

            if (char.IsAsciiDigit(c))
                return TokenType.Const;

            if (_state.IsMacro && IsMacroIdentChar(c, 0))
                return TokenType.Macro;

            if (CalcpadCharacterHelpers.IsLetterForTokenizer(c))
            {
                // Check if this is a valid identifier start character. IsUnitStart chars (μ, °) are
                // deliberately not used: unit classification is already handled by
                // _state.PreviousType == TokenType.Const and _state.IsUnits, and using them here
                // would misclassify standalone Greek letters like "μ = 5" as units.
                if (CalcpadCharacterHelpers.IsIdentifierStartChar(c))
                {
                    _state.IsUnitsAfterNumber = _state.PreviousType == TokenType.Const;
                    if (_state.IsUnits || _state.IsUnitsAfterNumber)
                        return TokenType.Units;
                    return TokenType.Variable;
                }
                // Character is valid inside identifier but cannot start one (e.g., _, digits, subscripts)
                // Tokenize as Variable so linter can flag it as undefined
                return TokenType.Variable;
            }

            if (c == '?')
                return TokenType.Input;

            return current;
        }

        /// <summary>
        /// Track variable and function definitions during tokenization.
        /// This handles complex cases like 'text'var = 5'more text' that regex cannot parse.
        /// </summary>
        private void TrackDefinitions(TokenType type, string text)
        {
            // Lint mode: pre-process all tokens except "=" (which needs isFirstDef info)
            if (_mode == TokenizerMode.Lint && !(type == TokenType.Operator && text == "="))
                TrackDefinitionsLint(type, text);

            switch (type)
            {
                case TokenType.Variable when IsInDefaultValue():
                case TokenType.Function when IsInDefaultValue():
                    break;

                // A string name is the #read target, so TYPE=X is not one
                case TokenType.StringVariable:
                    _expectingReadVariable = false;
                    break;

                case TokenType.Variable:
                    // This could be a variable definition - remember it
                    // If we later see "(" it becomes a function, if we see "=" it's confirmed
                    _pendingVariableName = text;
                    _pendingVariableLine = _state.Line;
                    _pendingFunctionName = null;
                    _pendingFunctionParenDepth = 0;
                    _pendingHasDefault = false;

                    // Track #read variables as defined so subsequent uses resolve correctly.
                    if (_expectingReadVariable)
                    {
                        if (!_definedVariables.Contains(text))
                        {
                            _definedVariables.Add(text);
                            _result.AddVariableDefinition(text, _state.Line);
                        }
                        _expectingReadVariable = false;
                    }
                    break;

                case TokenType.Function:
                    // At definition sites (f(x) = ...), the name stays as Function via ResolveType
                    // so track directly — this avoids it being misclassified as a variable assignment
                    if (_state.IsFunctionDefinition)
                    {
                        _pendingFunctionName = text;
                        _pendingFunctionLine = _state.Line;
                        _pendingHasDefault = false;
                        _pendingVariableName = null;
                        _pendingVariableLine = -1;
                    }
                    // At call sites for unknown functions, promote from pending variable
                    else if (_pendingVariableName != null)
                    {
                        _pendingFunctionName = _pendingVariableName;
                        _pendingFunctionLine = _pendingVariableLine;
                        _pendingHasDefault = false;
                        _pendingVariableName = null;
                        _pendingVariableLine = -1;
                    }
                    break;

                case TokenType.Bracket:
                    if (text == "(")
                    {
                        // If we have a pending variable, it's now a function call/definition
                        if (_pendingVariableName != null)
                        {
                            _pendingFunctionName = _pendingVariableName;
                            _pendingFunctionLine = _pendingVariableLine;
                            _pendingFunctionParenDepth = 1;
                            _pendingHasDefault = false;
                            _pendingVariableName = null;
                            _pendingVariableLine = -1;
                        }
                        else if (_pendingFunctionName != null)
                        {
                            // Nested parens inside function definition params
                            _pendingFunctionParenDepth++;
                        }
                    }
                    else if (text == ")")
                    {
                        // Closing paren - track depth
                        if (_pendingFunctionName != null && _pendingFunctionParenDepth > 0)
                        {
                            _pendingFunctionParenDepth--;
                        }
                    }
                    else
                    {
                        // Brackets in a default value keep the pending definition
                        if (_pendingFunctionName == null || _pendingFunctionParenDepth == 0)
                            ClearPendingDefinitions();
                    }
                    break;

                case TokenType.Keyword:
                    // Track #read keyword for element access detection (all modes)
                    if (text.TrimEnd().Equals("#read", StringComparison.OrdinalIgnoreCase))
                        _expectingReadVariable = true;
                    // Keywords clear pending state (same as previous default behavior)
                    ClearPendingDefinitions();
                    break;

                case TokenType.Operator:
                    if (text == "=")
                    {
                        // Inside function definition parens, = is a default value separator, not assignment
                        if (_pendingFunctionName != null && _pendingFunctionParenDepth > 0)
                        {
                            if (_state.IsFunctionDefinition)
                            {
                                _functionsWithDefaults.Add(_pendingFunctionName);
                                _pendingHasDefault = true;
                            }

                            break;
                        }

                        // Assignment operator - confirm definition or track reassignment
                        bool isFirstDef = false;

                        if (_pendingFunctionName != null && _pendingFunctionParenDepth == 0)
                        {
                            if (_definedFunctions.Contains(_pendingFunctionName))
                            {
                                // Reassignment of already-defined function
                                _result.VariableReassignments.Add((_pendingFunctionName, _pendingFunctionLine, 0));
                            }
                            else
                            {
                                // First definition: f(x) = ...
                                _definedFunctions.Add(_pendingFunctionName);
                                _result.AddFunctionDefinition(_pendingFunctionName, _pendingFunctionLine);
                                isFirstDef = true;
                            }
                        }
                        else if (_pendingVariableName != null)
                        {
                            if (_definedVariables.Contains(_pendingVariableName))
                            {
                                // Reassignment of already-defined variable
                                _result.VariableReassignments.Add((_pendingVariableName, _pendingVariableLine, 0));
                            }
                            else
                            {
                                // First definition: x = ...
                                _definedVariables.Add(_pendingVariableName);
                                _result.AddVariableDefinition(_pendingVariableName, _pendingVariableLine);
                                isFirstDef = true;
                            }
                        }

                        // Lint mode: start expression capture before clearing pending state
                        if (_mode == TokenizerMode.Lint)
                            OnEqualsSeenLint(isFirstDef);

                        ClearPendingDefinitions();
                    }
                    else if (text == "←")
                    {
                        // Outer scope assignment - always a reassignment, never creates definitions
                        if (_pendingFunctionName != null && _pendingFunctionParenDepth == 0)
                        {
                            _result.OuterScopeAssignments.Add((_pendingFunctionName, _pendingFunctionLine, 0));
                        }
                        else if (_pendingVariableName != null)
                        {
                            _result.OuterScopeAssignments.Add((_pendingVariableName, _pendingVariableLine, 0));
                        }
                        ClearPendingDefinitions();
                    }
                    else if (text != ";" && text != ",")
                    {
                        // Other operators (except separators) - these don't confirm/clear definitions
                        // e.g., in "x*y = 5" we want to clear because it's not a simple assignment
                        // But we need to be careful about function params like f(x; y)
                        if (_pendingFunctionName == null || _pendingFunctionParenDepth == 0)
                        {
                            // Not in a function definition params, so other operators clear the pending
                            _pendingVariableName = null;
                            _pendingVariableLine = -1;
                            if (_pendingFunctionParenDepth == 0)
                            {
                                // Function was already closed, this operator means it's not a definition
                                _pendingFunctionName = null;
                                _pendingFunctionLine = -1;
                            }
                        }
                    }
                    break;

                case TokenType.LocalVariable:
                    // Local variables in function params don't affect pending state
                    break;

                case TokenType.Const:
                case TokenType.Units:
                    // Constants and units don't affect pending definitions
                    break;

                case TokenType.Comment:
                case TokenType.Tag:
                case TokenType.HtmlComment:
                    // Comments don't affect pending definitions - allows for 'text'var = 5
                    break;

                default:
                    // Other token types clear pending state
                    ClearPendingDefinitions();
                    break;
            }
        }

        private bool IsInDefaultValue() =>
            _pendingHasDefault && _pendingFunctionName != null && _pendingFunctionParenDepth > 0;

        private void ClearPendingDefinitions()
        {
            _pendingVariableName = null;
            _pendingVariableLine = -1;
            _pendingFunctionName = null;
            _pendingFunctionLine = -1;
            _pendingFunctionParenDepth = 0;
            _pendingHasDefault = false;
        }

        /// <summary>
        /// True for an identifier followed by '=' inside a call that takes keyword arguments.
        /// </summary>
        private bool IsKeywordArgumentName(string text)
        {
            if ((_state.FunctionCallMask >> _state.BracketCount & 1) == 0)
                return false;

            var span = _state.Text.Span;
            var i = _state.TokenStartColumn + text.Length;
            while (i < span.Length && char.IsWhiteSpace(span[i]))
                ++i;

            return i < span.Length && span[i] == '=' &&
                   (i + 1 >= span.Length || span[i + 1] != '=');
        }

        private bool IsKnownFunction(string name)
        {
            return CalcpadBuiltIns.Functions.Contains(name) || Calcpad.Core.StringCalculator.IsFunction(name) ||
                   _definedFunctions.Contains(name) ||
                   _parent?._definedFunctions.Contains(name) == true;
        }

        private bool HasDefaults(string name) =>
            _functionsWithDefaults.Contains(name) || _parent?._functionsWithDefaults.Contains(name) == true;

        /// <summary>
        /// Uses the macros and variables that only exist once includes and macros expand. A
        /// resolved variable counts as known on lines after its first definition, and macro
        /// call arguments take their tokens from MacroParser's expansion.
        /// </summary>
        public void SetResolvedContent(StagedResolvedContent staged)
        {
            SetMacroParameters(staged.Stage2.MacroParameterOrder);
            _callSiteExpansions = staged.Stage3.CallSiteExpansions;
            _resolvedVariableLines = staged.Stage3.VariableFirstLines;
            _stringFirstLines = staged.Stage3.StringFirstLines;
            _defaultMacroCalls = staged.Stage2.MacroCalls;
        }

        private bool IsKnownVariable(string name)
        {
            return _localVariables.Contains(name) ||
                   _definedVariables.Contains(name) ||
                   _parent?._definedVariables.Contains(name) == true ||
                   CalcpadBuiltIns.CommonConstants.Contains(name) ||
                   _resolvedVariableLines != null &&
                   _resolvedVariableLines.TryGetValue(name, out var line) && line < _state.Line;
        }

        private bool IsKnownUnit(string name)
        {
            return _definedUnits.Contains(name) || _parent?._definedUnits.Contains(name) == true || IsBuiltInUnit(name);
        }

        private static bool IsBuiltInUnit(string name)
        {
            // Check against the actual built-in units from CalcpadBuiltIns
            return CalcpadBuiltIns.Units.Contains(name);
        }

        private bool IsKnownMacro(string name)
        {
            return _definedMacros.Contains(name);
        }

        private static bool IsDataExchangeKeyword(string keyword)
        {
            return keyword.Equals("#read", StringComparison.OrdinalIgnoreCase) ||
                   keyword.Equals("#write", StringComparison.OrdinalIgnoreCase) ||
                   keyword.Equals("#append", StringComparison.OrdinalIgnoreCase);
        }
    }
}
