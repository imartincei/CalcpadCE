
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using System.Web;

namespace Calcpad.Core
{
    public partial class ExpressionParser
    {
        private enum Keyword
        {
            None,
            Hide,
            Show,
            Pre,
            Post,
            End_Hide,
            End_Show,
            End_Pre,
            End_Post,
            Val,
            Equ,
            Noc,
            End_Val,
            End_Equ,
            End_Noc,
            NoSub,
            NoVar,
            VarSub,
            End_NoSub,
            End_NoVar,
            End_VarSub,
            Const,
            Split,
            Wrap,
            Deg,
            Rad,
            Gra,
            Round,
            Format,
            If,
            Else_If,
            Else,
            End_If,
            While,
            For,
            Repeat,
            Loop,
            Break,
            Continue,
            Local,
            Global,
            Pause,
            Input,
            Md,
            Read,
            Write,
            Append,
            Phasor,
            Complex,
            Settings,
            End_Settings,
            Ui,
            ProjectPath,
            LibraryPath,
            Html,
            Cpd,
            Markdown,
            End_Html,
            End_Cpd,
            End_Markdown,
            SkipLine
        }
        private enum KeywordResult
        {
            None,
            Continue,
            Break
        }

        private static string[] KeywordNames;
        private static Keyword[] KeywordValues;
        private static List<int>[] KeywordIndex;
        private static int MaxKeywordLength;

        private static void InitKeyWordStrings()
        {
            var n = 'z' - 'a';
            KeywordNames = Enum.GetNames<Keyword>().Skip(1).ToArray();
            MaxKeywordLength = KeywordNames.Max(s => s.Length);
            KeywordValues = Enum.GetValues<Keyword>().Skip(1).ToArray();
            KeywordIndex = new List<int>[n];
            for (int i = 0, len = KeywordNames.Length; i < len; ++i)
            {
                var lower = KeywordNames[i].ToLowerInvariant().Replace('_', ' ');
                KeywordNames[i] = lower;
                var j = lower[0] - 'a';
                if (KeywordIndex[j] is null)
                    KeywordIndex[j] = [i];
                else
                    KeywordIndex[j].Add(i);
            }
        }

        private static Keyword GetKeyword(ReadOnlySpan<char> s)
        {
            var n = Math.Min(MaxKeywordLength, s.Length - 1);
            if (n < 2)
                return Keyword.None;

            var i = char.ToLowerInvariant(s[1]) - 'a';
            if (i < 0 || i >= KeywordIndex.Length)
                return Keyword.None;

            var ind = KeywordIndex[i];
            if (ind is null)
                return Keyword.None;

            Span<char> lower = stackalloc char[n];
            s.Slice(1, n).ToLowerInvariant(lower);
            for (int j = 0; j < ind.Count; ++j)
            {
                var k = ind[j];
                var name = KeywordNames[k];
                // Whole word only, so #rounds is not #round
                if (lower.StartsWith(name) && (s.Length <= name.Length + 1 || !IsKeywordLetter(s[name.Length + 1])))
                    return KeywordValues[k];
            }
            return Keyword.None;
        }

        private static int KeywordEnd(ReadOnlySpan<char> s, int start)
        {
            var end = s[start..].IndexOfAny(' ', '\t');
            return end < 0 ? s.Length : start + end;
        }

        private static bool IsKeywordLetter(char c) => char.IsLetter(c) || c == '_';

        /// <summary>
        /// The number of characters a keyword occupies in the source line, including the leading '#'.
        /// </summary>
        private static int KeywordLength(Keyword keyword) =>
            KeywordNames[(int)keyword - 1].Length + 1;

        /// <summary>The mode keywords that act in the current mode: any opener, but only the matching #end.</summary>
        private bool IsActiveModeKeyword(Keyword keyword) => keyword switch
        {
            Keyword.Html or Keyword.Cpd or Keyword.Markdown => true,
            Keyword.End_Html => _parseMode == ParseMode.Html,
            Keyword.End_Markdown => _parseMode == ParseMode.Markdown,
            Keyword.End_Cpd => _parseMode == ParseMode.Cpd,
            _ => false
        };

        KeywordResult ParseKeyword(ReadOnlySpan<char> s, ref Keyword keyword)
        {
            if (s[0] == '#' && keyword == Keyword.None)
                keyword = GetKeyword(s);

            TrackMacroCalls(keyword, s);
            if (_postSkipDepth > 0)
            {
                if (keyword == Keyword.Post)
                    ++_postSkipDepth;
                else if (keyword == Keyword.End_Post)
                    --_postSkipDepth;

                keyword = Keyword.None;
                return KeywordResult.Continue;
            }

            var isModeKeyword = IsActiveModeKeyword(keyword);
            // Skipped lines must not cache their keyword, or a loop would replay it
            if (_modeSuppressed && !isModeKeyword)
            {
                keyword = Keyword.None;
                return KeywordResult.Continue;
            }

            // Everything else is content in #html/#markdown, so #if, #tag and #header all pass through
            if (IsNonCpdMode && !isModeKeyword)
                keyword = Keyword.None;

            if (keyword == Keyword.None)
            {
                if (s[0] != '#' || IsNonCpdMode)
                    return KeywordResult.None;

                if (_condition.IsSatisfied || !_calculate)
                {
                    var end = KeywordEnd(s, 0);
                    if (s[..end].Equals("#end", StringComparison.OrdinalIgnoreCase))
                    {
                        var next = s[end..].TrimStart();
                        if (!next.IsEmpty)
                            end = KeywordEnd(s, s.Length - next.Length);
                    }
                    var (from, to) = KeywordColumns(0, end);
                    AppendError(s.ToString(), string.Format(Messages.Invalid_keyword_0, s[..end].ToString()), _currentLine, "CPD-3403", CalcpadErrorKind.Syntax, from, to);
                }
                return KeywordResult.Continue;
            }

            switch (keyword)
            {
                case Keyword.Html: SetParseMode(s, keyword, ParseMode.Html); break;
                case Keyword.Cpd: SetParseMode(s, keyword, ParseMode.Cpd); break;
                case Keyword.Markdown: SetParseMode(s, keyword, ParseMode.Markdown); break;
                case Keyword.End_Html:
                case Keyword.End_Cpd:
                case Keyword.End_Markdown:
                    FlushMarkdown();
                    (_parseMode, _modeSuppressed) = _parseModeStack.Count > 0 ? _parseModeStack.Pop() : (ParseMode.Cpd, false);
                    break;
                case Keyword.Hide: SetVisibility(s, keyword, Settings.Math.ShowHiddenOutput && _isVisible); break;
                case Keyword.Show: SetVisibility(s, keyword, true); break;
                case Keyword.Pre: SetVisibility(s, keyword, !ForPrint); break;
                case Keyword.Post when EnableUi && !Settings.CalculatePost && !_isCheck && IsDirectiveConditionMet(s, keyword):
                    _postSkipDepth = 1;
                    break;
                case Keyword.Post: SetVisibility(s, keyword, !EnableUi); break;
                case Keyword.End_Hide:
                case Keyword.End_Show:
                case Keyword.End_Pre:
                case Keyword.End_Post:
                    _isVisible = _visibilityStack.Count > 0 ? _visibilityStack.Pop() : true;
                    break;
                case Keyword.Input: break; // Deprecated, kept so old documents still parse
                case Keyword.Pause:
                    return ParseKeywordPause();
                case Keyword.Val: SetOutputMode(s, keyword, 1); break;
                case Keyword.Equ: SetOutputMode(s, keyword, 0); break;
                case Keyword.Noc: SetOutputMode(s, keyword, -1); break;
                case Keyword.End_Val:
                case Keyword.End_Equ:
                case Keyword.End_Noc:
                    _isVal = _outputModeStack.Count > 0 ? _outputModeStack.Pop() : 0;
                    break;
                case Keyword.NoSub: SetSubstitution(s, keyword, MathParser.VariableSubstitutionOptions.VariablesOnly); break;
                case Keyword.NoVar: SetSubstitution(s, keyword, MathParser.VariableSubstitutionOptions.SubstitutionsOnly); break;
                case Keyword.VarSub: SetSubstitution(s, keyword, MathParser.VariableSubstitutionOptions.VariablesAndSubstitutions); break;
                case Keyword.End_NoSub:
                case Keyword.End_NoVar:
                case Keyword.End_VarSub:
                    _parser.VariableSubstitution = _substitutionStack.Count > 0 ?
                        _substitutionStack.Pop() :
                        MathParser.VariableSubstitutionOptions.VariablesAndSubstitutions;
                    break;
                case Keyword.Const:
                    _parser.IsConst = true;
                    return KeywordResult.None;
                case Keyword.Split or Keyword.Wrap or Keyword.Deg or Keyword.Rad or Keyword.Gra or
                     Keyword.Round or Keyword.Format or Keyword.Md or Keyword.Phasor or Keyword.Complex
                     when !IsEnabled():
                    break;
                case Keyword.Split:
                    _parser.Split = true;
                    break;
                case Keyword.Wrap:
                    _parser.Split = false;
                    break;
                case Keyword.Deg:
                    _parser.Degrees = 0;
                    break;
                case Keyword.Rad:
                    _parser.Degrees = 1;
                    break;
                case Keyword.Gra:
                    _parser.Degrees = 2;
                    break;
                case Keyword.Round:
                    ParseKeywordRound(s);
                    break;
                case Keyword.Format:
                    ParseKeywordFormat(s);
                    break;
                case Keyword.Repeat:
                    CheckLoopStart();
                    ParseKeywordRepeat(s);
                    break;
                case Keyword.For:
                    CheckLoopStart();
                    ParseKeywordFor(s);
                    break;
                case Keyword.While:
                    CheckLoopStart();
                    ParseKeywordWhile(s);
                    break;
                case Keyword.Loop:
                    if (_isCheck)
                        CheckLoopEnd(s);
                    else
                        ParseKeywordLoop(s);
                    break;
                case Keyword.Break:
                    if (ParseKeywordBreak())
                        return KeywordResult.Break;
                    break;
                case Keyword.Continue:
                    if (_isCheck && _checkLoops.Count == 0)
                        AppendError("#continue", Messages.continue_without_a_corresponding_repeat, _currentLine, "CPD-3105", CalcpadErrorKind.Structure);
                    else
                        ParseKeywordContinue();
                    break;
                case Keyword.Md:
                    ParseKeywordMd(s);
                    break;
                case Keyword.Read:
                    ParseKeywordRead(s);
                    break;
                case Keyword.Write:
                case Keyword.Append:
                    ParseKeywordWrite(s, keyword);
                    break;
                case Keyword.Phasor:
                    _parser.Phasor = true;
                    break;
                case Keyword.Complex:
                    _parser.Phasor = false;
                    break;
                case Keyword.Settings:
                    ParseKeywordSettings(s);
                    break;
                case Keyword.End_Settings:
                    if (_settingsStack.Count > 0)
                    {
                        var prior = _settingsStack.Pop();
                        foreach (var key in Enum.GetValues<SettingKey>())
                            ApplySetting(key, prior);
                    }
                    break;
                case Keyword.Ui:
                    return ParseKeywordUi(s);
                case Keyword.ProjectPath:
                case Keyword.LibraryPath:
                    ParseKeywordPathRoot(s);
                    break;
                default:
                    if (keyword != Keyword.Global && keyword != Keyword.Local)
                        return KeywordResult.None;
                    break;
            }
            return KeywordResult.Continue;
        }

        private void SetVisibility(ReadOnlySpan<char> s, Keyword keyword, bool value)
        {
            _visibilityStack.Push(_isVisible);
            // The check pass validates hidden lines too
            if (IsDirectiveConditionMet(s, keyword))
                _isVisible = value || _isCheck;
        }

        private void SetParseMode(ReadOnlySpan<char> s, Keyword keyword, ParseMode mode)
        {
            FlushMarkdown();
            _parseModeStack.Push((_parseMode, _modeSuppressed));
            _parseMode = mode;
            var kwdLength = KeywordLength(keyword);
            var hasCondition = s.Length > kwdLength && !s[kwdLength..].IsWhiteSpace();
            // Only the inline condition suppresses; an unsatisfied #if already disables the lines
            if (hasCondition && _calculate && IsEnabled() && !IsDirectiveConditionMet(s, keyword))
                _modeSuppressed = true;
        }

        private void SetOutputMode(ReadOnlySpan<char> s, Keyword keyword, int value)
        {
            _outputModeStack.Push(_isVal);
            if (IsDirectiveConditionMet(s, keyword))
                _isVal = value;
        }

        private void SetSubstitution(ReadOnlySpan<char> s, Keyword keyword, MathParser.VariableSubstitutionOptions value)
        {
            _substitutionStack.Push(_parser.VariableSubstitution);
            if (IsDirectiveConditionMet(s, keyword))
                _parser.VariableSubstitution = value;
        }

        private bool IsDirectiveConditionMet(ReadOnlySpan<char> s, Keyword keyword)
        {
            if (!IsEnabled())
                return false;

            var kwdLength = KeywordLength(keyword);
            if (s.Length <= kwdLength)
                return true;

            var expr = s[kwdLength..].Trim();
            if (expr.IsWhiteSpace())
                return true;

            if (!_calculate && !_isCheck)
                return false;

            try
            {
                // A leading quote stays a math condition here, so a note is an error
                var length = expr[0] is '\'' or '"' ? -1 : TextConditionLength(expr);
                if (length >= 0)
                {
                    var condition = expr[..length].ToString();
                    if (!_isCheck)
                        return EvalTextCondition(condition);

                    CheckTextCondition(condition);
                    return false;
                }
                _checkToken = null;
                if (StringsActive && HasStringMarker(expr))
                {
                    var text = expr.ToString();
                    if (_isCheck)
                    {
                        CheckMath(text);
                        return false;
                    }
                    SubstituteStrings(text, out text, false);
                    _parser.Parse(text);
                    ThrowIfNoValue(expr);
                }
                else
                    _parser.Parse(expr);

                if (_isCheck)
                    return false;

                _parser.Calculate();
                return Condition.IsTrue(_parser.Result);
            }
            catch (MathParserException ex)
            {
                ClearReads();
                AppendError(s.ToString(), ex, _currentLine);
                return false;
            }
        }

        KeywordResult ParseKeywordPause()
        {
            if (PauseMode == PauseBehavior.Step && _calculate && _condition.IsSatisfied &&
                (_loops.Count == 0 || !_loops.Peek().IsBroken))
                return StepPause();

            if (_isVisible && !_calculate)
                _sb.Append($"<p{HtmlId} class=\"cond\">#pause</p>");

            return KeywordResult.Continue;
        }

        private void ParseKeywordRound(ReadOnlySpan<char> s)
        {
            var kwdLength = KeywordLength(Keyword.Round);
            if (s.Length > kwdLength)
            {
                var expr = s[kwdLength..].Trim();
                if (expr.SequenceEqual("default"))
                    Settings.Math.Decimals = _decimals;
                else if (int.TryParse(expr, out int n))
                    Settings.Math.Decimals = n;
                else
                {
                    try
                    {
                        _checkToken = null;
                        if (StringsActive && HasStringMarker(expr) && _isCheck)
                        {
                            CheckMath(expr.ToString());
                            return;
                        }
                        _parser.Parse(SubstituteHeader(expr));
                        if (_calculate)
                        {
                            ThrowIfNoValue(expr);
                            _parser.Calculate();
                            Settings.Math.Decimals = (int)Math.Round(_parser.Real, MidpointRounding.AwayFromZero);
                        }
                    }
                    catch (MathParserException ex)
                    {
                        AppendError(s.ToString(), ex, _currentLine);
                    }
                }
            }
            else
                Settings.Math.Decimals = _decimals;
        }

        // Cuts a #for or #repeat header at its first comment, as a condition line is
        private ReadOnlySpan<char> SplitHeaderComment(ref ReadOnlySpan<char> header)
        {
            var i = FindCommentStart(header, true);
            if (i < 0)
                return [];

            var comment = header[i..];
            header = header[..i].Trim();
            return comment;
        }

        private void AppendHeaderComment(ReadOnlySpan<char> comment)
        {
            if (comment.IsEmpty)
                return;

            if (_sb[^1] != ' ')
                _sb.Append(' ');

            ParseTokens(GetTokens(comment), true, false);
        }

        private void AppendHeaderError(ReadOnlySpan<char> s, MathParserException ex, string name = null)
        {
            var text = s.ToString();
            name ??= ex.Name;
            var (a, b) = name is not null && _keywordOffset >= 0 ? FindName(text, name) : (-1, -1);
            if (a < 0)
                AppendError(text, ex, _currentLine);
            else
                AppendError(text, ex, _currentLine, _keywordOffset + a, _keywordOffset + b);
        }

        private void ParseKeywordRepeat(ReadOnlySpan<char> s)
        {
            if (SkipLoopStart())
                return;

            var kwdLength = KeywordLength(Keyword.Repeat);
            ReadOnlySpan<char> expression = s.Length > kwdLength ?
                s[kwdLength..].Trim() :
                [];
            var comment = SplitHeaderComment(ref expression);

            if (_calculate)
            {
                if (_condition.IsSatisfied)
                {
                    var count = 0d;
                    if (!expression.IsWhiteSpace())
                    {
                        try
                        {
                            _parser.Parse(SubstituteHeader(expression));
                            ThrowIfNoValue(expression);
                            _parser.Calculate();
                            if (_parser.Real > Loop.MaxCount)
                                AppendError(s.ToString(), string.Format(Messages.Number_of_iterations_exceeds_the_maximum_0, Loop.MaxCount), _currentLine, "CPD-5905", CalcpadErrorKind.Values);
                            else
                                count = Math.Round(_parser.Real, MidpointRounding.AwayFromZero);
                        }
                        catch (MathParserException ex)
                        {
                            AppendHeaderError(s, ex);
                        }
                    }
                    else
                        count = -1d;

                    _loops.Push(new RepeatLoop(_currentLine, count, _condition.Id) { SourceLine = _parser.Line });
                    if (!comment.IsEmpty)
                        ParseTokens(GetTokens(comment), false, false);
                }
            }
            else if (_isVisible)
            {
                if (expression.IsWhiteSpace() && comment.IsEmpty)
                    _sb.Append($"<p{HtmlId} class=\"cond\">#repeat</p><div class=\"indent\">");
                else
                {
                    try
                    {
                        _sb.Append($"<p{HtmlId}><span class=\"cond\">#repeat</span> ");
                        if (!expression.IsWhiteSpace())
                            _sb.Append($"<span class=\"eq\">{HeaderHtml(expression)}</span>");

                        AppendHeaderComment(comment);
                        _sb.Append("</p><div class=\"indent\">");
                    }
                    catch (MathParserException ex)
                    {
                        AppendHeaderError(s, ex);
                    }
                }
            }
        }

        private void ParseKeywordFor(ReadOnlySpan<char> s)
        {
            if (SkipLoopStart())
                return;

            var kwdLength = KeywordLength(Keyword.For);
            ReadOnlySpan<char> expression = s.Length > kwdLength ?
                s[kwdLength..].Trim() :
                [];
            var comment = SplitHeaderComment(ref expression);

            if (expression.IsWhiteSpace())
            {
                if (!_calculate || _condition.IsSatisfied)
                    throw Exceptions.ExpressionEmpty();
                return;
            }

            (int loopStart, int loopEnd) = GetForLoopLimits(expression);
            var varName = loopStart > -1 ? expression[..loopStart].Trim().ToString() : null;
            if (loopEnd <= loopStart || !Validator.IsVariable(varName))
            {
                if (!_calculate || _condition.IsSatisfied)
                    throw Exceptions.InvalidForHeader();
                return;
            }
            var startExpr = expression[(loopStart + 1)..loopEnd].Trim();
            var endExpr = expression[(loopEnd + 1)..].Trim();
            if (_isCheck)
                _checkDefined.Add(varName);
            if (_calculate)
            {
                if (_condition.IsSatisfied)
                {
                    try
                    {
                        _parser.Parse(SubstituteHeader(startExpr));
                        ThrowIfNoValue(startExpr);
                        _parser.Calculate();
                        var r1 = _parser.Result;
                        var u1 = _parser.Units;
                        _parser.Parse(SubstituteHeader(endExpr));
                        ThrowIfNoValue(endExpr);
                        _parser.Calculate();
                        var r2 = _parser.Result;
                        var u2 = _parser.Units;
                        IScalarValue start, end;
                        if (r1.IsReal && r2.IsReal)
                        {
                            start = new RealValue(r1.Re, u1);
                            end = new RealValue(r2.Re, u2);
                        }
                        else
                        {
                            start = new ComplexValue(r1, u1);
                            end = new ComplexValue(r2, u2);
                        }
                        var count = Math.Abs((end - start).Re) + 1;
                        if (count > Loop.MaxCount)
                        {
                            AppendError(s.ToString(), string.Format(Messages.Number_of_iterations_exceeds_the_maximum_0, Loop.MaxCount), _currentLine, "CPD-5905", CalcpadErrorKind.Values);
                            return;
                        }
                        var counter = _parser.GetVariableRef(varName);
                        _loops.Push(new ForLoop(_currentLine, start, end, counter, _condition.Id) { SourceLine = _parser.Line });
                        _parser.SetVariable(varName, start);
                        if (!comment.IsEmpty)
                            ParseTokens(GetTokens(comment), false, false);
                    }
                    catch (MathParserException ex)
                    {
                        AppendHeaderError(s, ex);
                    }
                }
            }
            else if (_isVisible)
            {
                try
                {
                    var varHtml = new HtmlWriter(null, _parser.Phasor).FormatVariable(varName, string.Empty, false);
                    var startHtml = HeaderHtml(startExpr);
                    var endHtml = HeaderHtml(endExpr);
                    _sb.Append($"<p{HtmlId}><span class=\"cond\">#for</span> <span class=\"eq\">{varHtml} = {startHtml} : {endHtml}</span>");
                    AppendHeaderComment(comment);
                    _sb.Append("</p><div class=\"indent\">");
                }
                catch (MathParserException ex)
                {
                    AppendHeaderError(s, ex);
                }
            }
        }

        private void ParseKeywordWhile(ReadOnlySpan<char> s)
        {
            if (SkipLoopStart())
                return;

            var kwdLength = KeywordLength(Keyword.While);
            ReadOnlySpan<char> expression = s.Length > kwdLength ?
                s[kwdLength..].Trim() :
                [];

            if (expression.IsWhiteSpace())
            {
                if (!_calculate || _condition.IsSatisfied)
                    throw Exceptions.ExpressionEmpty();
                return;
            }

            if (_calculate)
            {
                if (_condition.IsSatisfied)
                {
                    try
                    {
                        var value = EvalWhileCondition(expression, out var commentStart);
                        _condition.SetCondition(Keyword.While - Keyword.If, _currentLine, _parser.Line);
                        _condition.Check(value);
                        if (_condition.IsSatisfied)
                        {
                            _loops.Push(new WhileLoop(_currentLine, expression.ToString(), _condition.Id) { SourceLine = _parser.Line });
                            if (commentStart >= 0)
                                ParseTokens(GetTokens(expression[commentStart..]), false, false);
                        }
                    }
                    catch (MathParserException ex)
                    {
                        AppendHeaderError(s, ex);
                    }
                }
            }
            else if (_isVisible)
            {
                try
                {
                    _sb.Append($"<p{HtmlId}><span class=\"cond\">#while</span> ");
                    if (_keywordOffset >= 0)
                        _lineOffset = _keywordOffset + kwdLength + (s.Length - kwdLength - s[kwdLength..].TrimStart().Length);

                    ParseTokens(GetTokens(expression, true, true), true, false);
                    _sb.Append("</p><div class=\"indent\">");
                }
                catch (MathParserException ex)
                {
                    AppendHeaderError(s, ex);
                }
            }
        }

        private Complex EvalWhileCondition(ReadOnlySpan<char> expression, out int commentStart)
        {
            var length = TextConditionLength(expression);
            if (length >= 0)
            {
                commentStart = length < expression.Length ? length : -1;
                return EvalTextCondition(expression[..length].ToString()) ? 1d : 0d;
            }
            commentStart = FindCommentStart(expression, true);
            var condition = commentStart < 0 ? expression : expression[..commentStart];
            _parser.Parse(SubstituteHeader(condition));
            ThrowIfNoValue(condition);
            _parser.Calculate();
            return _parser.Result;
        }

        private void ParseKeywordLoop(ReadOnlySpan<char> s)
        {
            if (_calculate)
            {
                if (_skippedLoops.TryPeek(out var skippedId) && skippedId == _condition.Id)
                    _skippedLoops.Pop();
                else if (_condition.IsSatisfied)
                {
                    if (_loops.Count == 0)
                        AppendError(s.ToString(), Messages.loop_without_a_corresponding_repeat, _currentLine, "CPD-3105", CalcpadErrorKind.Structure);
                    else
                    {
                        var next = _loops.Peek();
                        if (next.Id != _condition.Id)
                            AppendError(s.ToString(), Messages.Entangled_if__end_if__and_repeat__loop_blocks, _currentLine, "CPD-3105", CalcpadErrorKind.Structure);
                        else if (!Iterate(next, true))
                            _loops.Pop();
                    }
                }
                else if (_condition.IsLoop)
                {
                    // #continue found the #while condition false
                    if (_loops.TryPeek(out var loop) && loop.Id == _condition.Id)
                        _loops.Pop();

                    _condition.SetCondition(Condition.RemoveConditionKeyword);
                }
            }
            else if (_isVisible)
                _sb.Append($"</div><p{HtmlId} class=\"cond\">#loop</p>");
        }

        private bool Iterate(Loop loop, bool removeWhileCondition)
        {
            if (loop is ForLoop forLoop)
                forLoop.IncrementCounter();
            else if (loop is WhileLoop && loop.IsBroken)
            {
                if (removeWhileCondition)
                    _condition.SetCondition(Condition.RemoveConditionKeyword);
            }
            else if (loop is WhileLoop whileLoop)
            {
                var expression = whileLoop.Condition;
                _condition.Check(EvalWhileCondition(expression, out var commentStart));
                if (_condition.IsSatisfied)
                {
                    if (commentStart >= 0 && commentStart < expression.Length - 1)
                        ParseTokens(GetTokens(expression.AsSpan(commentStart)), false, false);
                }
                else
                {
                    if (removeWhileCondition)
                        _condition.SetCondition(Condition.RemoveConditionKeyword);

                    loop.Break();
                }
            }
            if (loop.Iterate(ref _currentLine))
            {
                _parser.ResetStack();
                return true;
            }
            return false;
        }

        private bool ParseKeywordBreak()
        {
            if (_calculate)
            {
                if (IsEnabled())
                {
                    if (_loops.Count != 0)
                        _loops.Peek().Break();
                    else
                        return true;
                }
            }
            else if (_isVisible)
                _sb.Append($"<p{HtmlId} class=\"cond\">#break</p>");

            return false;
        }

        internal void ParseKeywordContinue()
        {
            if (_calculate)
            {
                if (IsEnabled())
                {
                    if (_loops.Count == 0)
                        AppendError("#continue", Messages.continue_without_a_corresponding_repeat, _currentLine, "CPD-3105", CalcpadErrorKind.Structure);
                    else
                    {
                        var loop = _loops.Peek();
                        if (Iterate(loop, false))
                            while (_condition.Id > loop.Id)
                                _condition.SetCondition(Condition.RemoveConditionKeyword);
                        else
                            loop.Break();
                    }
                }
            }
            else if (_isVisible)
                _sb.Append($"<p{HtmlId} class=\"cond\">#continue</p>");
        }

        private static (int, int) GetForLoopLimits(ReadOnlySpan<char> expression)
        {
            (int start, int end) = (-1, -1);
            int n1 = 0, n2 = 0, n3 = 0;
            for (int i = 0, len = expression.Length; i < len; ++i)
            {
                switch (expression[i])
                {
                    case '=': start = i; break;
                    case ':' when n1 == 0 && n2 == 0 && n3 == 0: end = i; return (start, end);
                    case '(': ++n1; break;
                    case ')': --n1; break;
                    case '{': ++n2; break;
                    case '}': --n2; break;
                    case '[': ++n3; break;
                    case ']': --n3; break;
                }
            }
            return (start, end);
        }

        private void ParseKeywordFormat(ReadOnlySpan<char> s)
        {
            var kwdLength = KeywordLength(Keyword.Format);
            if (s.Length > kwdLength)
            {
                var expr = s[kwdLength..].Trim();
                if (expr.SequenceEqual("default"))
                    Settings.Math.FormatString = null;
                else
                {
                    var format = expr.ToString();
                    if (Validator.IsValidFormatString(format))
                        Settings.Math.FormatString = format;
                    else
                        AppendError("#format " + format, string.Format(Messages.Invalid_format_string_0, format), _currentLine, "CPD-3601", CalcpadErrorKind.Syntax);
                }
            }
            else
                Settings.Math.FormatString = null;
        }
        private void ParseKeywordPathRoot(ReadOnlySpan<char> s)
        {
            // MacroParser already declared and validated this line against the folder of the file that wrote it.
            if (_hasInheritedPathRoots)
                return;

            PathRoots.IsDeclaration(s, out var isProject, out var start, out var length);
            if (length == 0)
            {
                AppendError(s.ToString(), string.Format(Messages.Missing_path_value_0,
                    isProject ? "#ProjectPath" : "#LibraryPath"), _currentLine, "CPD-1106", CalcpadErrorKind.Syntax);
                return;
            }

            var rawValue = s.Slice(start, length).ToString();
            var declaringDir = !string.IsNullOrEmpty(SourceFilePath)
                ? System.IO.Path.GetDirectoryName(SourceFilePath) : null;
            if (!_pathRoots.TryDeclare(isProject, rawValue, declaringDir, out var error))
                AppendError(s.ToString(), error, _currentLine, "CPD-1106", CalcpadErrorKind.Syntax);
        }

        private const string SettingsKeyword = "#settings";

        private void ParseKeywordSettings(ReadOnlySpan<char> s)
        {
            // Pushed even when invalid so each #end settings pairs with its opener.
            SettingsDto prior = new();
            _settingsStack.Push(prior);
            if (!IsEnabled())
                return;

            var json = s[SettingsKeyword.Length..].Trim();
            var jsonStart = s.Length - s[SettingsKeyword.Length..].TrimStart().Length;
            var (from, to) = json.IsEmpty ? KeywordColumns(0, s.Length) : KeywordColumns(jsonStart, jsonStart + json.Length);
            var text = s.ToString();
            if (json.IsEmpty)
            {
                SettingsError(string.Format(Messages.Invalid_JSON_in_0, SettingsKeyword));
                return;
            }
            if (_isCheck)
                foreach (var key in SettingsDto.UnknownKeys(json.ToString()))
                    RecordWarning(string.Format(Messages.Unrecognized_setting_0, key), "CPD-3413", from, to);

            try
            {
                var dto = SettingsDto.Parse(json.ToString());
                if (dto is null)
                    return;

                CaptureSettings(dto, prior);
                HashSet<SettingKey> invalid = null;
                foreach (var error in dto.Validate())
                {
                    (invalid ??= []).Add(error.Key);
                    SettingsError(error.Message);
                }

                foreach (SettingKey key in Enum.GetValues<SettingKey>())
                    if (invalid is null || !invalid.Contains(key))
                        ApplySetting(key, dto);
            }
            catch (JsonException)
            {
                SettingsError(IsJson(json) ? Messages.A_settings_value_has_the_wrong_type : string.Format(Messages.Invalid_JSON_in_0, SettingsKeyword));
            }

            void SettingsError(string message) =>
                AppendError(text, message, _currentLine, "CPD-3413", CalcpadErrorKind.Syntax, from, to);
        }

        private void ParseKeywordMd(ReadOnlySpan<char> s)
        {
            var kwdLength = KeywordLength(Keyword.Md);
            if (s.Length > kwdLength)
            {
                var expr = s[kwdLength..].Trim();
                if (expr.Equals("on", StringComparison.OrdinalIgnoreCase))
                    _isMarkdownOn = true;
                else if (expr.Equals("off", StringComparison.OrdinalIgnoreCase))
                    _isMarkdownOn = false;
                else
                    AppendError(s.ToString(), string.Format(Messages.Invalid_keyword_0, expr.ToString()), _currentLine, "CPD-3403", CalcpadErrorKind.Syntax);
            }
            else
                _isMarkdownOn = true;
        }

        private void ParseKeywordRead(ReadOnlySpan<char> s)
        {
            if (_calculate)
            {
                if (IsEnabled())
                {
                    var sourceDir = !string.IsNullOrEmpty(SourceFilePath)
                        ? System.IO.Path.GetDirectoryName(SourceFilePath) : null;
                    var options = new ReadWriteOptions(s, 0, sourceDir, _pathRoots);
                    if (options.Name.IsEmpty)
                        return;

                    options.CheckName(true);
                    if (options.IsText)
                    {
                        ReadText(options, s);
                        if (_isVisible)
                            ReportDataExchageResult(options, "read from");

                        return;
                    }
                    var data = DataExchange.Read(options);
                    if (options.Type == 'V')
                        _parser.SetVector(options.Name, data, options.IsHp);
                    else
                        _parser.SetMatrix(options.Name, data, options.Type, options.IsHp);

                    if (_isVisible)
                        ReportDataExchageResult(options, "read from");
                }
            }
            else if (_isCheck)
            {
                var options = new ReadWriteOptions(s, 0, null, _pathRoots);
                var name = options.Name.ToString();
                options.CheckName(true);
                if (options.IsText)
                    DeclareText(name, options.Type == 'T');

                _checkDefined.Add(name);
            }
            else if (_isVisible)
            {
                var options = new ReadWriteOptions(s, 0, null, _pathRoots);
                if (!options.Name.IsEmpty && options.IsText)
                    DeclareText(options.Name.ToString(), options.Type == 'T');

                _sb.Append($"<p><span{HtmlId} class=\"cond\">#read</span> {s[KeywordLength(Keyword.Read)..]}</p>");
            }
        }

        private void ParseKeywordWrite(ReadOnlySpan<char> s, Keyword keyword)
        {
            if (_calculate)
            {
                if (IsEnabled())
                {
                    var sourceDir = !string.IsNullOrEmpty(SourceFilePath)
                        ? System.IO.Path.GetDirectoryName(SourceFilePath) : null;
                    var options = new ReadWriteOptions(s, keyword - Keyword.Read, sourceDir, _pathRoots);
                    if (options.Name.IsEmpty)
                        return;

                    options.CheckName(false);
                    var kind = options.Type;
                    if (options.IsStringName)
                        kind = WriteText(options);
                    else
                        DataExchange.Write(options, _parser.GetMatrix(options.Name.ToString(), options.Type), AllowDataWrite);

                    if (_isVisible)
                        ReportDataExchageResult(options, keyword == Keyword.Write ? "written to" : "appended to",
                            AllowDataWrite, kind);
                }
            }
            else if (_isCheck)
            {
                var options = new ReadWriteOptions(s, keyword - Keyword.Read, null, _pathRoots);
                if (!options.Name.IsEmpty)
                {
                    options.CheckName(false);
                    if (options.IsStringName)
                    {
                        var name = options.Name.ToString();
                        if (!IsDeclaredString(name))
                            throw Exceptions.UndefinedMacro(name);

                        try
                        {
                            if (!_mixedKinds.Contains(name))
                                CheckWriteKind(name, options.Type);
                        }
                        catch (MathParserException ex)
                        {
                            AppendHeaderError(s, ex, name);
                        }
                    }
                }
            }
            else if (_isVisible)
            {
                var kwdLength = KeywordLength(keyword);
                _sb.Append($"<p><span{HtmlId} class=\"cond\">{s[..kwdLength]}</span> {s[kwdLength..]}</p>");
            }
        }

        private void ReadText(ReadWriteOptions options, ReadOnlySpan<char> line)
        {
            if (!StringsActive)
                throw Exceptions.InvalidVariableName(options.Name.ToString());

            var name = options.Name.ToString();
            var isTable = options.Type == 'T';
            if (isTable)
            {
                var rows = DataExchange.Read(options);
                SetTable(name, rows.Length == 0 ? new StringTable(1, 1) : StringTable.FromRows(rows));
            }
            else
                SetString(name, DataExchange.ReadText(options));

            if (Trace is not null)
            {
                Trace.CurrentExpression = line.ToString();
                Trace.PendingTarget = name;
                Trace.Assign(name, isTable ? TraceValueKind.Table : TraceValueKind.String, _parser.Line);
            }
        }

        private void CheckWriteKind(string name, char type)
        {
            var isTable = _tableNames.Contains(name);
            if (type == 'X' && isTable)
                throw Exceptions.TableUsedAsString(name);

            if (type == 'T' && !isTable)
                throw Exceptions.NotATable(name);
        }

        private char WriteText(ReadWriteOptions options)
        {
            var name = options.Name.ToString();
            if (!IsDeclaredString(name))
                throw Exceptions.UndefinedMacro(name);

            CheckWriteKind(name, options.Type);
            var isTable = _tableNames.Contains(name);

            if (isTable)
            {
                DataExchange.Write(options, [.. (_tables.TryGetValue(name, out var table) ? table : throw Exceptions.UndefinedMacro(name)).Rows()], AllowDataWrite, true);
                return 'T';
            }
            DataExchange.WriteText(options, StringValue(name), AllowDataWrite);
            return 'X';
        }

        private void ReportDataExchageResult(ReadWriteOptions options, string command, bool done = true, char type = '\0')
        {
            var variable = options.Name.ToString();
            var kind = !options.IsStringName ? "Matrix" : _tableNames.Contains(variable) ? "Table" : "String";
            var label = options.IsStringName
                ? HttpUtility.HtmlEncode(variable)
                : new HtmlWriter(Settings.Math, false).FormatVariable(variable, string.Empty, true);
            _sb.Append($"<p{HtmlId}>")
               .Append($"{kind} <span class=\"eq\">{label}</span>")
               .Append(done ? $" was successfully {command} " : $" will be {command} ");

            // Embedded data has no file to name, and no link to it that would lead anywhere.
            // Neither does a deferred write: the file may not exist yet.
            if (options.Data.IsEmpty)
            {
                var name = $"{options.Path}.{options.Ext}";
                if (done)
                    _sb.Append($"<a href=\"file:///{options.FullPath.Replace('\\', '/')}\">{name}</a>");
                else
                    _sb.Append(name);
            }
            else
                _sb.Append("embedded data");

            if (options.IsExcel)
            {
                if (!options.Sheet.IsEmpty)
                    _sb.Append($"@{options.Sheet}");
                if (!options.Start.IsEmpty)
                    _sb.Append($"!{options.Start}");
                if (!options.End.IsEmpty)
                    _sb.Append($":{options.End}");
            }
            else
            {
                if (!options.Start.IsEmpty)
                    _sb.Append($"@{options.Start}");
                if (!options.End.IsEmpty)
                    _sb.Append($":{options.End}");

                _sb.Append($" <small>SEP</small>='{options.Separator}'");
            }
            _sb.Append($" <small>TYPE</small>={(type == '\0' ? options.Type : type)}");
            _sb.Append("</p>");
        }
    }
}
